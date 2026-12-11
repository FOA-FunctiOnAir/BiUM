using BiUM.Core.Common.Configs;
using BiUM.Core.Locking;
using BiUM.Infrastructure.Services.Locking;
using BiUM.Specialized.Database;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Logging;
using Npgsql;
using System;
using System.Data.Common;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace BiUM.Specialized.Services.Locking;

public sealed class DatabaseDistributedLock : DistributedLockBase
{
    public static readonly TimeSpan DefaultKeepAliveInterval = TimeSpan.FromSeconds(10);

    private const int SqlServerResourceMaxLength = 255;

    private readonly DatabaseOptions _databaseOptions;
    private readonly string _applicationName;
    private readonly ILogger<DatabaseDistributedLock> _logger;

    public DatabaseDistributedLock(DatabaseOptions databaseOptions, BiAppOptions biAppOptions, ILogger<DatabaseDistributedLock> logger)
        : base(biAppOptions)
    {
        if (databaseOptions.Type is not (DatabaseTypes.PostgreSQL or DatabaseTypes.MSSQL))
        {
            throw new NotSupportedException($"Database distributed lock is not supported for '{databaseOptions.Type}'.");
        }

        ArgumentException.ThrowIfNullOrWhiteSpace(databaseOptions.ConnectionString);

        _databaseOptions = databaseOptions;
        _applicationName = DatabaseConnectionStrings.GetApplicationName(biAppOptions.Domain, ".Lock");
        _logger = logger;
    }

    public static long ToPostgreSqlLockId(string resource)
    {
        return BitConverter.ToInt64(SHA256.HashData(Encoding.UTF8.GetBytes(resource)), 0);
    }

    public static string ToSqlServerResource(string resource)
    {
        return resource.Length <= SqlServerResourceMaxLength ? resource : Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(resource)));
    }

    protected override Task<IDistributedLockHandle?> TryAcquireCoreAsync(string key, CancellationToken cancellationToken)
    {
        return _databaseOptions.Type == DatabaseTypes.PostgreSQL
            ? TryAcquirePostgreSqlAsync(key, cancellationToken)
            : TryAcquireSqlServerAsync(key, cancellationToken);
    }

    private async Task<IDistributedLockHandle?> TryAcquirePostgreSqlAsync(string key, CancellationToken cancellationToken)
    {
        var builder = new NpgsqlConnectionStringBuilder(DatabaseConnectionStrings.ForNpgsql(_databaseOptions.ConnectionString!, _applicationName));
        var lockId = ToPostgreSqlLockId($"{builder.Database}:{key}");

        builder.Database = "postgres";
        builder.Pooling = false;

        var connection = new NpgsqlConnection(builder.ConnectionString);

        try
        {
            await connection.OpenAsync(cancellationToken);

            await using var command = new NpgsqlCommand("SELECT pg_try_advisory_lock(@lockId)", connection);

            command.Parameters.AddWithValue("lockId", lockId);

            if (await command.ExecuteScalarAsync(cancellationToken) is not true)
            {
                await connection.DisposeAsync();

                return null;
            }
        }
        catch
        {
            await connection.DisposeAsync();

            throw;
        }

        var handle = new Handle(key, connection, () =>
        {
            var release = new NpgsqlCommand("SELECT pg_advisory_unlock(@lockId)", connection);

            release.Parameters.AddWithValue("lockId", lockId);

            return release;
        }, _logger);

        handle.Start();

        return handle;
    }

    private async Task<IDistributedLockHandle?> TryAcquireSqlServerAsync(string key, CancellationToken cancellationToken)
    {
        var builder = new SqlConnectionStringBuilder(DatabaseConnectionStrings.ForSqlServer(_databaseOptions.ConnectionString!, _applicationName));
        var resource = ToSqlServerResource($"{builder.InitialCatalog}:{key}");

        builder.InitialCatalog = "master";
        builder.Pooling = false;

        var connection = new SqlConnection(builder.ConnectionString);

        try
        {
            await connection.OpenAsync(cancellationToken);

            await using var command = new SqlCommand(
                "DECLARE @result int; EXEC @result = sp_getapplock @Resource = @resource, @LockMode = 'Exclusive', @LockOwner = 'Session', @LockTimeout = 0; SELECT @result;",
                connection);

            command.Parameters.AddWithValue("@resource", resource);

            if (await command.ExecuteScalarAsync(cancellationToken) is not int result || result < 0)
            {
                await connection.DisposeAsync();

                return null;
            }
        }
        catch
        {
            await connection.DisposeAsync();

            throw;
        }

        var handle = new Handle(key, connection, () =>
        {
            var release = new SqlCommand("EXEC sp_releaseapplock @Resource = @resource, @LockOwner = 'Session';", connection);

            release.Parameters.AddWithValue("@resource", resource);

            return release;
        }, _logger);

        handle.Start();

        return handle;
    }

    private sealed class Handle : IDistributedLockHandle
    {
        private readonly DbConnection _connection;
        private readonly Func<DbCommand> _releaseCommandFactory;
        private readonly ILogger _logger;
        private readonly CancellationTokenSource _lost = new();
        private readonly CancellationTokenSource _stop = new();
        private readonly SemaphoreSlim _connectionGate = new(1, 1);
        private Task _keepAliveTask = Task.CompletedTask;
        private int _disposed;

        public Handle(string key, DbConnection connection, Func<DbCommand> releaseCommandFactory, ILogger logger)
        {
            Key = key;
            _connection = connection;
            _releaseCommandFactory = releaseCommandFactory;
            _logger = logger;
        }

        public string Key { get; }

        public CancellationToken LockLost => _lost.Token;

        public void Start()
        {
            _keepAliveTask = Task.Run(KeepAliveLoopAsync);
        }

        public async ValueTask DisposeAsync()
        {
            if (Interlocked.Exchange(ref _disposed, 1) == 1)
            {
                return;
            }

            await _stop.CancelAsync();

            try
            {
                await _keepAliveTask;
            }
            catch (OperationCanceledException)
            {
            }

            await _connectionGate.WaitAsync();

            try
            {
                await using var release = _releaseCommandFactory();

                await release.ExecuteNonQueryAsync();
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Database lock '{Key}' could not be released explicitly; closing the connection releases it.", Key);
            }
            finally
            {
                await _connection.DisposeAsync();

                _connectionGate.Release();
            }

            _connectionGate.Dispose();
            _stop.Dispose();
            _lost.Dispose();
        }

        private async Task KeepAliveLoopAsync()
        {
            using var timer = new PeriodicTimer(DefaultKeepAliveInterval);

            try
            {
                while (await timer.WaitForNextTickAsync(_stop.Token))
                {
                    await _connectionGate.WaitAsync(_stop.Token);

                    try
                    {
                        await using var command = _connection.CreateCommand();

                        command.CommandText = "SELECT 1";

                        await command.ExecuteScalarAsync(_stop.Token);
                    }
                    catch (Exception ex) when (ex is not OperationCanceledException)
                    {
                        _logger.LogWarning(ex, "Database lock '{Key}' was lost because its connection failed.", Key);

                        await _lost.CancelAsync();

                        return;
                    }
                    finally
                    {
                        _connectionGate.Release();
                    }
                }
            }
            catch (OperationCanceledException)
            {
            }
        }
    }
}
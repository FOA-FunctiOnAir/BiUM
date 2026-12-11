using BiUM.Core.Common.Configs;
using BiUM.Core.Database.Native;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Logging;
using Npgsql;
using System;
using System.Collections.Generic;
using System.Data;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace BiUM.Specialized.Database.Native;

internal sealed class NativeDatabaseInitialiser
{
    private const string HistoryTable = "\"public\".\"__NATIVE_MIGRATION_HISTORY\"";
    private const string SqlServerHistoryTable = "[dbo].[__NATIVE_MIGRATION_HISTORY]";
    private const int SqlServerDatabaseExistsErrorNumber = 1801;

    private readonly IEnumerable<NativeDatabaseRegistration> _registrations;
    private readonly IEnumerable<NativeSchemaMigration> _migrations;
    private readonly ILogger<NativeDatabaseInitialiser> _logger;

    public NativeDatabaseInitialiser(
        IEnumerable<NativeDatabaseRegistration> registrations,
        IEnumerable<NativeSchemaMigration> migrations,
        ILogger<NativeDatabaseInitialiser> logger)
    {
        _registrations = registrations;
        _migrations = migrations;
        _logger = logger;
    }

    public async Task InitialiseAsync(CancellationToken cancellationToken)
    {
        foreach (var registration in _registrations)
        {
            if (registration.DatabaseType == DatabaseTypes.MSSQL)
            {
                await EnsureSqlServerDatabaseAsync(registration, cancellationToken);
                await ApplySqlServerMigrationsAsync(registration, cancellationToken);

                continue;
            }

            await EnsureDatabaseAsync(registration, cancellationToken);
            await ApplyMigrationsAsync(registration, cancellationToken);
        }
    }

    private async Task EnsureDatabaseAsync(NativeDatabaseRegistration registration, CancellationToken cancellationToken)
    {
        var builder = new NpgsqlConnectionStringBuilder(registration.ConnectionString);
        var databaseName = builder.Database;

        if (string.IsNullOrWhiteSpace(databaseName))
        {
            throw new InvalidOperationException($"Native database {registration.Name} connection string has no database name.");
        }

        builder.Database = "postgres";
        builder.Pooling = false;

        await using var connection = new NpgsqlConnection(builder.ConnectionString);

        await connection.OpenAsync(cancellationToken);

        await using (var existsCommand = new NpgsqlCommand("SELECT 1 FROM pg_database WHERE datname = @name", connection))
        {
            existsCommand.Parameters.AddWithValue("name", databaseName);

            if (await existsCommand.ExecuteScalarAsync(cancellationToken) is not null)
            {
                return;
            }
        }

        try
        {
            await using var createCommand = new NpgsqlCommand($"CREATE DATABASE \"{databaseName.Replace("\"", "\"\"", StringComparison.Ordinal)}\"", connection);

            await createCommand.ExecuteNonQueryAsync(cancellationToken);

            _logger.LogInformation("Native database {Database} created", databaseName);
        }
        catch (PostgresException ex) when (ex.SqlState == PostgresErrorCodes.DuplicateDatabase)
        {
            _logger.LogInformation("Native database {Database} already created by another instance", databaseName);
        }
    }

    private async Task ApplyMigrationsAsync(NativeDatabaseRegistration registration, CancellationToken cancellationToken)
    {
        var migrations = GetMigrations(registration);

        if (migrations.Count == 0)
        {
            return;
        }

        var builder = new NpgsqlConnectionStringBuilder(registration.ConnectionString)
        {
            Pooling = false,
            CommandTimeout = 0
        };

        await using var connection = new NpgsqlConnection(builder.ConnectionString);

        await connection.OpenAsync(cancellationToken);

        await using (var lockCommand = new NpgsqlCommand("SELECT pg_advisory_lock(hashtext('__native_migration'))", connection))
        {
            await lockCommand.ExecuteNonQueryAsync(cancellationToken);
        }

        try
        {
            await using (var historyCommand = new NpgsqlCommand($"CREATE TABLE IF NOT EXISTS {HistoryTable} (\"ID\" text PRIMARY KEY, \"APPLIED_AT\" timestamptz NOT NULL DEFAULT now())", connection))
            {
                await historyCommand.ExecuteNonQueryAsync(cancellationToken);
            }

            var applied = new HashSet<string>(StringComparer.Ordinal);

            await using (var appliedCommand = new NpgsqlCommand($"SELECT \"ID\" FROM {HistoryTable}", connection))
            await using (var reader = await appliedCommand.ExecuteReaderAsync(cancellationToken))
            {
                while (await reader.ReadAsync(cancellationToken))
                {
                    applied.Add(reader.GetString(0));
                }
            }

            foreach (var migration in migrations.Where(migration => !applied.Contains(migration.Id)))
            {
                await using var transaction = await connection.BeginTransactionAsync(cancellationToken);

                await using (var migrationCommand = new NpgsqlCommand(migration.Sql, connection, transaction))
                {
                    await migrationCommand.ExecuteNonQueryAsync(cancellationToken);
                }

                await using (var insertCommand = new NpgsqlCommand($"INSERT INTO {HistoryTable} (\"ID\") VALUES (@id)", connection, transaction))
                {
                    insertCommand.Parameters.AddWithValue("id", migration.Id);

                    await insertCommand.ExecuteNonQueryAsync(cancellationToken);
                }

                await transaction.CommitAsync(cancellationToken);

                _logger.LogInformation("Native migration {MigrationId} applied to {Database}", migration.Id, registration.Name);
            }
        }
        finally
        {
            await using var unlockCommand = new NpgsqlCommand("SELECT pg_advisory_unlock(hashtext('__native_migration'))", connection);

            await unlockCommand.ExecuteNonQueryAsync(CancellationToken.None);
        }
    }

    private async Task EnsureSqlServerDatabaseAsync(NativeDatabaseRegistration registration, CancellationToken cancellationToken)
    {
        var builder = new SqlConnectionStringBuilder(registration.ConnectionString);
        var databaseName = builder.InitialCatalog;

        if (string.IsNullOrWhiteSpace(databaseName))
        {
            throw new InvalidOperationException($"Native database {registration.Name} connection string has no database name.");
        }

        builder.InitialCatalog = "master";
        builder.Pooling = false;

        await using var connection = new SqlConnection(builder.ConnectionString);

        await connection.OpenAsync(cancellationToken);

        await using (var existsCommand = new SqlCommand("SELECT 1 FROM sys.databases WHERE name = @name", connection))
        {
            existsCommand.Parameters.Add(new SqlParameter("@name", SqlDbType.NVarChar, 128) { Value = databaseName });

            if (await existsCommand.ExecuteScalarAsync(cancellationToken) is not null)
            {
                return;
            }
        }

        try
        {
            await using var createCommand = new SqlCommand($"CREATE DATABASE {SqlServerNativeDatabase.Quote(databaseName)}", connection);

            await createCommand.ExecuteNonQueryAsync(cancellationToken);

            _logger.LogInformation("Native database {Database} created", databaseName);
        }
        catch (SqlException ex) when (ex.Number == SqlServerDatabaseExistsErrorNumber)
        {
            _logger.LogInformation("Native database {Database} already created by another instance", databaseName);
        }
    }

    private async Task ApplySqlServerMigrationsAsync(NativeDatabaseRegistration registration, CancellationToken cancellationToken)
    {
        var migrations = GetMigrations(registration);

        if (migrations.Count == 0)
        {
            return;
        }

        var builder = new SqlConnectionStringBuilder(registration.ConnectionString)
        {
            Pooling = false
        };

        await using var connection = new SqlConnection(builder.ConnectionString);

        await connection.OpenAsync(cancellationToken);

        await using (var lockCommand = new SqlCommand("DECLARE @result int; EXEC @result = sp_getapplock @Resource = '__native_migration', @LockMode = 'Exclusive', @LockOwner = 'Session', @LockTimeout = -1; SELECT @result;", connection))
        {
            lockCommand.CommandTimeout = 0;

            var result = Convert.ToInt32(await lockCommand.ExecuteScalarAsync(cancellationToken), CultureInfo.InvariantCulture);

            if (result < 0)
            {
                throw new InvalidOperationException($"Could not acquire native migration lock for {registration.Name} (sp_getapplock returned {result}).");
            }
        }

        try
        {
            await using (var historyCommand = new SqlCommand($"IF OBJECT_ID(N'{SqlServerHistoryTable}', N'U') IS NULL CREATE TABLE {SqlServerHistoryTable} ([ID] nvarchar(450) NOT NULL PRIMARY KEY, [APPLIED_AT] datetime2 NOT NULL DEFAULT SYSUTCDATETIME())", connection))
            {
                await historyCommand.ExecuteNonQueryAsync(cancellationToken);
            }

            var applied = new HashSet<string>(StringComparer.Ordinal);

            await using (var appliedCommand = new SqlCommand($"SELECT [ID] FROM {SqlServerHistoryTable}", connection))
            await using (var reader = await appliedCommand.ExecuteReaderAsync(cancellationToken))
            {
                while (await reader.ReadAsync(cancellationToken))
                {
                    applied.Add(reader.GetString(0));
                }
            }

            foreach (var migration in migrations.Where(migration => !applied.Contains(migration.Id)))
            {
                await using var transaction = (SqlTransaction)await connection.BeginTransactionAsync(cancellationToken);

                await using (var migrationCommand = new SqlCommand(migration.Sql, connection, transaction))
                {
                    migrationCommand.CommandTimeout = 0;

                    await migrationCommand.ExecuteNonQueryAsync(cancellationToken);
                }

                await using (var insertCommand = new SqlCommand($"INSERT INTO {SqlServerHistoryTable} ([ID]) VALUES (@id)", connection, transaction))
                {
                    insertCommand.Parameters.Add(new SqlParameter("@id", SqlDbType.NVarChar, 450) { Value = migration.Id });

                    await insertCommand.ExecuteNonQueryAsync(cancellationToken);
                }

                await transaction.CommitAsync(cancellationToken);

                _logger.LogInformation("Native migration {MigrationId} applied to {Database}", migration.Id, registration.Name);
            }
        }
        finally
        {
            await using var unlockCommand = new SqlCommand("EXEC sp_releaseapplock @Resource = '__native_migration', @LockOwner = 'Session';", connection);

            await unlockCommand.ExecuteNonQueryAsync(CancellationToken.None);
        }
    }

    private List<NativeSchemaMigration> GetMigrations(NativeDatabaseRegistration registration)
    {
        return _migrations
            .Where(migration => string.Equals(migration.Database, registration.Name, StringComparison.OrdinalIgnoreCase))
            .OrderBy(migration => migration.Id, StringComparer.Ordinal)
            .ToList();
    }
}

internal sealed record NativeDatabaseRegistration(string Name, string DatabaseType, string ConnectionString);
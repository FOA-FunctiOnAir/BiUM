using BiUM.Core.Common.Configs;
using BiUM.Infrastructure.Common.Models;
using BiUM.Infrastructure.Persistence.ValueConverters;
using BiUM.Specialized.Database;
using FluentAssertions;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Npgsql;
using System.ComponentModel.DataAnnotations.Schema;
using System.Text.Json;
using Xunit;

namespace BiUM.Tests.Database;

public sealed class UtcDateTimeConventionTests : IAsyncLifetime
{
    private const string ConnectionVariable = "BIUM_BOLT_PG_TEST";

    private static readonly DateTime Utc1544 = new(2026, 10, 25, 15, 44, 12, DateTimeKind.Utc);

    private readonly string _postgresDatabase = $"bium_utc_it_{Guid.NewGuid():N}"[..28];

    private static string? AdminConnectionString => Environment.GetEnvironmentVariable(ConnectionVariable) is { Length: > 0 } value ? value : null;

    public async Task InitializeAsync()
    {
        if (AdminConnectionString is null)
        {
            return;
        }

        await ExecuteAdminAsync($"CREATE DATABASE \"{_postgresDatabase}\"");
    }

    public async Task DisposeAsync()
    {
        if (AdminConnectionString is null)
        {
            return;
        }

        NpgsqlConnection.ClearAllPools();

        await ExecuteAdminAsync($"DROP DATABASE IF EXISTS \"{_postgresDatabase}\" WITH (FORCE)");
    }

    [Fact]
    public async Task Sqlite_ShouldStoreDateTimeAsUtcAndReadItBackWithUtcKind()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");

        await connection.OpenAsync();

        var unspecifiedId = Guid.NewGuid();
        var localId = Guid.NewGuid();
        var local = new DateTime(2026, 10, 25, 18, 44, 12, DateTimeKind.Local);

        await using (var context = CreateContext(o => o.UseSqlite(connection)))
        {
            _ = await context.Database.EnsureCreatedAsync();

            context.Samples.Add(new UtcSample { Id = unspecifiedId, At = DateTime.SpecifyKind(Utc1544, DateTimeKind.Unspecified), OptionalAt = Utc1544 });
            context.Samples.Add(new UtcSample { Id = localId, At = local, OptionalAt = null });

            _ = await context.SaveChangesAsync();
            await (context.Database.CurrentTransaction?.CommitAsync() ?? Task.CompletedTask);
        }

        await using (var context = CreateContext(o => o.UseSqlite(connection)))
        {
            var rows = await context.Samples.AsNoTracking().ToDictionaryAsync(x => x.Id);

            rows[unspecifiedId].At.Should().Be(Utc1544);
            rows[unspecifiedId].At.Kind.Should().Be(DateTimeKind.Utc);
            rows[unspecifiedId].OptionalAt!.Value.Kind.Should().Be(DateTimeKind.Utc);
            rows[localId].At.Should().Be(local.ToUniversalTime());
            rows[localId].At.Kind.Should().Be(DateTimeKind.Utc);
            rows[localId].OptionalAt.Should().BeNull();

            JsonSerializer.Serialize(rows[unspecifiedId].At).Should().Be("\"2026-10-25T15:44:12Z\"");

            var filtered = await context.Samples.AsNoTracking().Where(x => x.At >= DateTime.SpecifyKind(Utc1544, DateTimeKind.Unspecified)).Select(x => x.Id).ToListAsync();

            filtered.Should().Contain(unspecifiedId);
        }
    }

    [Fact]
    public void Model_ShouldUseUtcConverterForDateTimePropertiesOutsidePostgreSql()
    {
        using var connection = new SqliteConnection("Data Source=:memory:");
        using var context = CreateContext(o => o.UseSqlite(connection));

        var entity = context.Model.FindEntityType(typeof(UtcSample))!;

        entity.FindProperty(nameof(UtcSample.At))!.GetValueConverter().Should().BeOfType<UtcDateTimeValueConverter>();
        entity.FindProperty(nameof(UtcSample.OptionalAt))!.GetValueConverter().Should().BeOfType<UtcDateTimeValueConverter>();
    }

    [Fact]
    public void Model_ShouldKeepNpgsqlNativeDateTimeMapping()
    {
        using var context = CreateContext(o => o.UseNpgsql("Host=localhost;Database=none"));

        var entity = context.Model.FindEntityType(typeof(UtcSample))!;

        entity.FindProperty(nameof(UtcSample.At))!.GetValueConverter().Should().BeNull();
        entity.FindProperty(nameof(UtcSample.At))!.GetColumnType().Should().Be("timestamp with time zone");
    }

    [PostgresFact]
    public async Task PostgreSql_ShouldReadTimestamptzWithUtcKind()
    {
        var id = Guid.NewGuid();
        var connectionString = new NpgsqlConnectionStringBuilder(AdminConnectionString) { Database = _postgresDatabase }.ConnectionString;

        await using (var context = CreateContext(o => o.UseNpgsql(connectionString)))
        {
            _ = await context.Database.EnsureCreatedAsync();

            context.Samples.Add(new UtcSample { Id = id, At = Utc1544, OptionalAt = Utc1544 });

            _ = await context.SaveChangesAsync();
            await (context.Database.CurrentTransaction?.CommitAsync() ?? Task.CompletedTask);
        }

        await using (var context = CreateContext(o => o.UseNpgsql(connectionString)))
        {
            var row = await context.Samples.AsNoTracking().SingleAsync(x => x.Id == id && x.At.Year == 2026);

            row.At.Should().Be(Utc1544);
            row.At.Kind.Should().Be(DateTimeKind.Utc);
            row.OptionalAt!.Value.Kind.Should().Be(DateTimeKind.Utc);
            JsonSerializer.Serialize(row.At).Should().Be("\"2026-10-25T15:44:12Z\"");
        }
    }

    private static UtcSampleContext CreateContext(Action<DbContextOptionsBuilder<UtcSampleContext>> configure)
    {
        var services = new ServiceCollection();

        services.AddSingleton(Options.Create(new BiAppOptions { Environment = "Test", Domain = "BiUM.Tests", Port = 0, EncryptionKey = string.Empty }));

        var builder = new DbContextOptionsBuilder<UtcSampleContext>();

        configure(builder);

        return new UtcSampleContext(services.BuildServiceProvider(), builder.Options);
    }

    private static async Task ExecuteAdminAsync(string sql)
    {
        await using var connection = new NpgsqlConnection(new NpgsqlConnectionStringBuilder(AdminConnectionString) { Database = "postgres" }.ConnectionString);

        await connection.OpenAsync();

        await using var command = new NpgsqlCommand(sql, connection);

        _ = await command.ExecuteNonQueryAsync();
    }

    [Table("UTC_SAMPLE")]
    public sealed class UtcSample : BaseEntity
    {
        [Column("AT")]
        public DateTime At { get; set; }

        [Column("OPTIONAL_AT")]
        public DateTime? OptionalAt { get; set; }
    }

    public sealed class UtcSampleContext : BaseDbContext
    {
        public UtcSampleContext(IServiceProvider serviceProvider, DbContextOptions<UtcSampleContext> options)
            : base(serviceProvider, options, (Specialized.Interceptors.EntitySaveChangesInterceptor)null!)
        {
        }

        public DbSet<UtcSample> Samples => Set<UtcSample>();
    }

    private sealed class PostgresFactAttribute : FactAttribute
    {
        public PostgresFactAttribute()
        {
            if (AdminConnectionString is null)
            {
                Skip = $"Set {ConnectionVariable} to a PostgreSQL server connection string (no database) to run.";
            }
        }
    }
}
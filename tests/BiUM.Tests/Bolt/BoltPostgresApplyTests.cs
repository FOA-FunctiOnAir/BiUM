using BiUM.Bolt.Database;
using BiUM.Bolt.Database.Entities;
using BiUM.Core.Common.Configs;
using BiUM.Core.Constants;
using BiUM.Infrastructure.Common.Models;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Npgsql;
using System.ComponentModel.DataAnnotations.Schema;
using Xunit;
using static BiUM.Tests.Bolt.BoltBulkApplyTests;

namespace BiUM.Tests.Bolt;

public sealed class BoltPostgresApplyTests : IAsyncLifetime
{
    public const string ConnectionVariable = "BIUM_BOLT_PG_TEST";

    private static readonly DateOnly Day = new(2026, 12, 19);

    private readonly string _boltDatabase = $"bium_bolt_it_{Guid.NewGuid():N}"[..28] + "_bolt";
    private readonly string _localDatabase = $"bium_bolt_it_{Guid.NewGuid():N}"[..28] + "_local";

    public async Task InitializeAsync()
    {
        if (AdminConnectionString is null)
        {
            return;
        }

        await ExecuteAdminAsync($"CREATE DATABASE \"{_boltDatabase}\"");
        await ExecuteAdminAsync($"CREATE DATABASE \"{_localDatabase}\"");

        await using var bolt = CreateContext(_boltDatabase);
        await using var local = CreateContext(_localDatabase);

        _ = await bolt.Database.EnsureCreatedAsync();
        _ = await local.Database.EnsureCreatedAsync();
    }

    public async Task DisposeAsync()
    {
        if (AdminConnectionString is null)
        {
            return;
        }

        NpgsqlConnection.ClearAllPools();

        await ExecuteAdminAsync($"SELECT pg_terminate_backend(pid) FROM pg_stat_activity WHERE datname IN ('{_boltDatabase}', '{_localDatabase}') AND pid <> pg_backend_pid()");
        await ExecuteAdminAsync($"DROP DATABASE IF EXISTS \"{_boltDatabase}\" WITH (FORCE)");
        await ExecuteAdminAsync($"DROP DATABASE IF EXISTS \"{_localDatabase}\" WITH (FORCE)");
    }

    [PostgresFact]
    public async Task Equalize_ShouldApplyAllPendingInOneRunAndDropStages()
    {
        var p1 = Guid.NewGuid();
        var p3 = Guid.NewGuid();
        var p4 = Guid.NewGuid();
        var c1 = Guid.NewGuid();
        var n1 = Guid.NewGuid();
        var n2 = Guid.NewGuid();
        var t1 = Guid.NewGuid();
        var t2 = Guid.NewGuid();

        await SeedAsync(_boltDatabase,
            new ApplyParent { Id = p1, Code = "A" },
            new ApplyParent { Id = p3, Code = "C", Deleted = true },
            new ApplyParent { Id = p4, Code = "D" },
            new ApplyChild { Id = c1, ParentRefId = p1 },
            new ApplyNode { Id = n1 },
            new ApplyNode { Id = n2, ParentId = n1 },
            new ApplyTranslation { Id = t1, RecordId = p1 });

        await SeedAsync(_localDatabase,
            new ApplyParent { Id = p1, Code = "old", Secret = "local-secret" },
            new ApplyParent { Id = p3, Code = "C" },
            new ApplyParent { Id = p4, Code = "D" },
            new ApplyTranslation { Id = t2, RecordId = p1 });

        var last = await AddTransactionsAsync(
            ("Children", false, new TimeOnly(10, 0, 0), [c1]),
            ("Nodes", false, new TimeOnly(10, 0, 1), [n2, n1]),
            ("Parents", false, new TimeOnly(10, 0, 2), [p1, p3, p4]),
            ("Translations", false, new TimeOnly(10, 0, 3), [t1]),
            ("Translations", true, new TimeOnly(10, 0, 4), [t2]));

        var result = await EqualizeAsync();

        result.Error.Should().BeNull();
        result.AppliedRows.Should().Be(7);
        result.AppliedGroups.Should().Be(5);

        await using (var local = CreateContext(_localDatabase))
        {
            var parents = await local.Parents.IgnoreQueryFilters().AsNoTracking().ToDictionaryAsync(x => x.Id);

            parents[p1].Code.Should().Be("A");
            parents[p1].Secret.Should().Be("local-secret");
            parents[p3].Deleted.Should().BeTrue();
            parents[p4].Code.Should().Be("D");
            (await local.Children.AsNoTracking().SingleAsync()).ParentRefId.Should().Be(p1);
            (await local.Nodes.AsNoTracking().Select(x => x.Id).ToListAsync()).Should().BeEquivalentTo([n1, n2]);
            (await local.Translations.AsNoTracking().Select(x => x.Id).ToListAsync()).Should().Equal(t1);

            var status = await local.Set<BoltStatus>().AsNoTracking().SingleAsync(x => x.Active);

            status.LastTransactionId.Should().Be(last);
            status.Error.Should().BeNull();
        }

        (await CountStageTablesAsync()).Should().Be(0);

        var second = await EqualizeAsync();

        second.Error.Should().BeNull();
        second.PendingGroups.Should().Be(0);
        second.AppliedRows.Should().Be(0);
    }

    [PostgresFact]
    public async Task Equalize_ShouldSkipRowsThatAreTheSame()
    {
        var p1 = Guid.NewGuid();

        await SeedAsync(_boltDatabase, new ApplyParent { Id = p1, Code = "A", Created = Day });
        await SeedAsync(_localDatabase, new ApplyParent { Id = p1, Code = "A", Created = Day.AddDays(-3) });

        _ = await AddTransactionsAsync(("Parents", false, new TimeOnly(10, 0), [p1]));

        var result = await EqualizeAsync();

        result.Error.Should().BeNull();
        result.AppliedRows.Should().Be(0);
        result.ClearedKeys.Should().Be(0);
    }

    [PostgresFact]
    public async Task Equalize_ShouldStopOnSchemaDifferenceWithoutApplying()
    {
        var p1 = Guid.NewGuid();

        await SeedAsync(_boltDatabase, new ApplyParent { Id = p1, Code = "A" });
        await ExecuteAsync(_boltDatabase, "ALTER TABLE dbo.\"APPLY_PARENT\" ADD COLUMN \"EXTRA\" text");

        _ = await AddTransactionsAsync(("Parents", false, new TimeOnly(10, 0), [p1]));

        var result = await EqualizeAsync();

        result.Error.Should().Contain("dbo.APPLY_PARENT.EXTRA: only in Bolt");

        await using var local = CreateContext(_localDatabase);

        (await local.Parents.IgnoreQueryFilters().CountAsync()).Should().Be(0);
        (await local.Set<BoltStatus>().AsNoTracking().SingleAsync(x => x.Active)).LastTransactionId.Should().BeNull();
        (await CountStageTablesAsync()).Should().Be(0);
    }

    [PostgresFact]
    public async Task Equalize_ShouldRollBackEverythingWhenOneTableFails()
    {
        var existing = Guid.NewGuid();
        var conflicting = Guid.NewGuid();
        var node = Guid.NewGuid();

        await ExecuteAsync(_localDatabase, "CREATE UNIQUE INDEX \"UX_APPLY_PARENT_CODE\" ON dbo.\"APPLY_PARENT\" (\"CODE\")");
        await SeedAsync(_localDatabase, new ApplyParent { Id = existing, Code = "X" });
        await SeedAsync(_boltDatabase, new ApplyParent { Id = conflicting, Code = "X" }, new ApplyNode { Id = node });

        _ = await AddTransactionsAsync(
            ("Nodes", false, new TimeOnly(10, 0), [node]),
            ("Parents", false, new TimeOnly(10, 1), [conflicting]));

        var result = await EqualizeAsync();

        result.Error.Should().NotBeNullOrEmpty();

        await using var local = CreateContext(_localDatabase);

        (await local.Nodes.CountAsync()).Should().Be(0);
        (await local.Parents.IgnoreQueryFilters().Select(x => x.Id).ToListAsync()).Should().Equal(existing);
        (await local.Set<BoltStatus>().AsNoTracking().SingleAsync(x => x.Active)).Error.Should().Contain("UX_APPLY_PARENT_CODE");
        (await CountStageTablesAsync()).Should().Be(0);
    }

    private static string? AdminConnectionString => Environment.GetEnvironmentVariable(ConnectionVariable) is { Length: > 0 } value ? value : null;

    private async Task<BiUM.Bolt.Services.BoltEqualizeResult> EqualizeAsync()
    {
        var services = new ServiceCollection();

        services.AddLogging();

        await using var provider = services.BuildServiceProvider();
        await using var bolt = CreateContext(_boltDatabase);
        await using var local = CreateContext(_localDatabase);

        var options = Options.Create(new BoltOptions
        {
            Enable = true,
            Branch = "Production",
            Server = string.Empty,
            ConnectionString = string.Empty,
            Environment = BiAppEnvironments.Production
        });

        return await new PostgresInitialiser(provider, options, bolt, local).EqualizeAsync();
    }

    private async Task<Guid> AddTransactionsAsync(params (string Table, bool Delete, TimeOnly Time, Guid[] Ids)[] transactions)
    {
        await using var bolt = CreateContext(_boltDatabase);

        var rows = transactions
            .Select(x => new BoltTransaction
            {
                TableName = x.Table,
                Ids = string.Join(";", x.Ids),
                Delete = x.Delete,
                Created = Day,
                CreatedTime = x.Time,
                CorrelationId = Guid.NewGuid()
            })
            .ToList();

        bolt.AddRange(rows);

        _ = await bolt.SaveChangesAsync();

        return rows[^1].Id;
    }

    private static async Task SeedAsync(string database, params object[] entities)
    {
        await using var context = CreateContext(database);

        context.AddRange(entities);

        _ = await context.SaveChangesAsync();
    }

    private async Task<long> CountStageTablesAsync()
    {
        await using var connection = new NpgsqlConnection(DatabaseConnectionString(_localDatabase));

        await connection.OpenAsync();

        await using var command = new NpgsqlCommand("SELECT count(*) FROM pg_class WHERE relname LIKE 'bolt\\_%' AND relpersistence = 't'", connection);

        return (long)(await command.ExecuteScalarAsync())!;
    }

    private static async Task ExecuteAsync(string database, string sql)
    {
        await using var connection = new NpgsqlConnection(DatabaseConnectionString(database));

        await connection.OpenAsync();

        await using var command = new NpgsqlCommand(sql, connection) { CommandTimeout = 0 };

        _ = await command.ExecuteNonQueryAsync();
    }

    private static Task ExecuteAdminAsync(string sql)
    {
        return ExecuteAsync("postgres", sql);
    }

    private static string DatabaseConnectionString(string database)
    {
        return new NpgsqlConnectionStringBuilder(AdminConnectionString) { Database = database, Pooling = true }.ConnectionString;
    }

    private static PostgresApplyContext CreateContext(string database)
    {
        return new PostgresApplyContext(new DbContextOptionsBuilder<PostgresApplyContext>()
            .UseNpgsql(DatabaseConnectionString(database), o => o.EnableRetryOnFailure())
            .Options);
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

    private sealed class PostgresInitialiser : BoltDbContextInitialiser<PostgresApplyContext, PostgresApplyContext>
    {
        public PostgresInitialiser(IServiceProvider serviceProvider, IOptions<BoltOptions> boltOptions, PostgresApplyContext boltDbContext, PostgresApplyContext dbContext)
            : base(serviceProvider, boltOptions, boltDbContext, dbContext)
        {
        }
    }

    [Table("APPLY_NODE", Schema = "dbo")]
    public sealed class ApplyNode : BaseEntity
    {
        [Column("PARENT_ID")]
        public Guid? ParentId { get; set; }
    }

    public sealed class PostgresApplyContext : DbContext
    {
        public PostgresApplyContext(DbContextOptions<PostgresApplyContext> options)
            : base(options)
        {
        }

        public DbSet<ApplyParent> Parents => Set<ApplyParent>();

        public DbSet<ApplyChild> Children => Set<ApplyChild>();

        public DbSet<ApplyNode> Nodes => Set<ApplyNode>();

        public DbSet<ApplyTranslation> Translations => Set<ApplyTranslation>();

        public DbSet<BoltStatus> BoltStatuses => Set<BoltStatus>();

        public DbSet<BoltTransaction> BoltTransactions => Set<BoltTransaction>();

        protected override void OnModelCreating(ModelBuilder modelBuilder)
        {
            _ = modelBuilder.Entity<ApplyChild>().HasOne<ApplyParent>().WithMany().HasForeignKey(x => x.ParentRefId);
            _ = modelBuilder.Entity<ApplyTranslation>().HasOne<ApplyParent>().WithMany().HasForeignKey(x => x.RecordId);
            _ = modelBuilder.Entity<ApplyNode>().HasOne<ApplyNode>().WithMany().HasForeignKey(x => x.ParentId);
        }
    }
}
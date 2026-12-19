using BiUM.Bolt.Database;
using BiUM.Bolt.Database.Entities;
using BiUM.Core.Common.Configs;
using BiUM.Core.Constants;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Xunit;

namespace BiUM.Tests.Bolt;

public sealed class BoltEqualizeTests
{
    [Fact]
    public async Task EqualizeAsync_ShouldDoNothingWhenTheEnvironmentDoesNotRead()
    {
        var test = Create(BiAppEnvironments.Development);

        await test.AddStatusAsync(Guid.NewGuid());

        var result = await test.Initialiser.EqualizeAsync();

        result.Error.Should().BeNull();
        result.PendingGroups.Should().Be(0);
        (await test.StatusesAsync()).Should().ContainSingle();
    }

    [Fact]
    public async Task EqualizeAsync_ShouldKeepTheLastTransactionAndStoreTheErrorWhenApplyFails()
    {
        var test = Create(BiAppEnvironments.Production);
        var lastTransactionId = Guid.NewGuid();

        await test.AddStatusAsync(lastTransactionId);

        var result = await test.Initialiser.EqualizeAsync();

        result.Error.Should().Contain("PostgreSQL and MSSQL");
        result.AppliedGroups.Should().Be(0);

        var statuses = await test.StatusesAsync();
        var active = statuses.Single(x => x.Active);

        statuses.Should().HaveCount(2);
        active.LastTransactionId.Should().Be(lastTransactionId);
        active.Error.Should().Contain(nameof(NotSupportedException));
    }

    [Fact]
    public async Task EqualizeAsync_ShouldDeactivateStaleStatusRows()
    {
        var test = Create(BiAppEnvironments.Production);
        var newest = Guid.NewGuid();

        await test.AddStatusAsync(Guid.NewGuid(), new TimeOnly(9, 0));
        await test.AddStatusAsync(newest, new TimeOnly(10, 0));

        _ = await test.Initialiser.EqualizeAsync();

        var statuses = await test.StatusesAsync();

        statuses.Should().HaveCount(3);
        statuses.Should().ContainSingle(x => x.Active).Which.LastTransactionId.Should().Be(newest);
    }

    [Fact]
    public async Task GetPendingAsync_ShouldCountTransactionsAfterTheLastApplied()
    {
        var test = Create(BiAppEnvironments.Production);
        var day = new DateOnly(2026, 12, 19);
        var groupA = Guid.NewGuid();
        var groupB = Guid.NewGuid();
        var applied = await test.AddTransactionAsync(day, new TimeOnly(9, 0), groupA);

        _ = await test.AddTransactionAsync(day, new TimeOnly(10, 0), groupA);
        _ = await test.AddTransactionAsync(day, new TimeOnly(10, 1), groupB);
        _ = await test.AddTransactionAsync(day, new TimeOnly(10, 2), groupB);

        await test.AddStatusAsync(applied.Id);

        var pending = await test.Initialiser.GetPendingAsync();

        pending.PendingTransactions.Should().Be(3);
        pending.PendingGroups.Should().Be(2);
        pending.LastAppliedTransactionAt.Should().Be(day.ToDateTime(new TimeOnly(9, 0)));
    }

    private static TestSetup Create(string environment)
    {
        var services = new ServiceCollection();

        services.AddLogging();

        var provider = services.BuildServiceProvider();
        var options = Options.Create(new BoltOptions
        {
            Enable = true,
            Branch = "Production",
            Server = string.Empty,
            ConnectionString = string.Empty,
            Environment = environment
        });

        var main = new EqualizeContext(new DbContextOptionsBuilder<EqualizeContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        var bolt = new EqualizeContext(new DbContextOptionsBuilder<EqualizeContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);

        return new TestSetup(new TestInitialiser(provider, options, bolt, main), main, bolt);
    }

    private sealed record TestSetup(TestInitialiser Initialiser, EqualizeContext Main, EqualizeContext Bolt)
    {
        public async Task AddStatusAsync(Guid lastTransactionId, TimeOnly? createdTime = null)
        {
            _ = Main.Add(new BoltStatus
            {
                Active = true,
                LastTransactionId = lastTransactionId,
                Created = new DateOnly(2026, 12, 19),
                CreatedTime = createdTime ?? new TimeOnly(12, 0)
            });

            _ = await Main.SaveChangesAsync();

            Main.ChangeTracker.Clear();
        }

        public async Task<BoltTransaction> AddTransactionAsync(DateOnly created, TimeOnly createdTime, Guid correlationId)
        {
            var transaction = new BoltTransaction
            {
                TableName = "Unknown",
                Ids = Guid.NewGuid().ToString(),
                Created = created,
                CreatedTime = createdTime,
                CorrelationId = correlationId
            };

            _ = Bolt.Add(transaction);

            _ = await Bolt.SaveChangesAsync();

            Bolt.ChangeTracker.Clear();

            return transaction;
        }

        public Task<List<BoltStatus>> StatusesAsync()
        {
            return Main.Set<BoltStatus>().IgnoreQueryFilters().AsNoTracking().ToListAsync();
        }
    }

    private sealed class TestInitialiser : BoltDbContextInitialiser<EqualizeContext, EqualizeContext>
    {
        public TestInitialiser(IServiceProvider serviceProvider, IOptions<BoltOptions> boltOptions, EqualizeContext boltDbContext, EqualizeContext dbContext)
            : base(serviceProvider, boltOptions, boltDbContext, dbContext)
        {
        }
    }

    private sealed class EqualizeContext : DbContext
    {
        public EqualizeContext(DbContextOptions<EqualizeContext> options)
            : base(options)
        {
        }

        public DbSet<BoltStatus> BoltStatuses => Set<BoltStatus>();

        public DbSet<BoltTransaction> BoltTransactions => Set<BoltTransaction>();
    }
}
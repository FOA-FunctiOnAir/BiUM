using BiUM.Bolt.Database;
using BiUM.Bolt.Database.Entities;
using BiUM.Bolt.Services;
using BiUM.Contract.Models;
using BiUM.Core.Audit;
using BiUM.Core.Common.Attributes;
using BiUM.Core.Common.Configs;
using BiUM.Core.Constants;
using BiUM.Infrastructure.Common.Models;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using System.ComponentModel.DataAnnotations.Schema;
using Xunit;
using BoltExtensions = BiUM.Bolt.Database.Extensions;

namespace BiUM.Tests.Bolt;

public sealed class BoltTests
{
    [Theory]
    [InlineData(true, "Development", BiAppEnvironments.Development, true, false)]
    [InlineData(true, "Local", BiAppEnvironments.Development, false, false)]
    [InlineData(true, "Production", BiAppEnvironments.Production, false, true)]
    [InlineData(true, "Development", BiAppEnvironments.Production, false, true)]
    [InlineData(true, "Sandbox", BiAppEnvironments.Sandbox, false, true)]
    [InlineData(false, "Development", BiAppEnvironments.Development, false, false)]
    [InlineData(false, "Production", BiAppEnvironments.Production, false, false)]
    public void BoltOptions_ShouldAllowWriteOnlyInDevelopmentAndReadOutsideDevelopment(bool enable, string branch, string environment, bool canWrite, bool canRead)
    {
        var options = new BoltOptions
        {
            Enable = enable,
            Branch = branch,
            Server = string.Empty,
            ConnectionString = string.Empty,
            Environment = environment
        };

        options.CanWrite.Should().Be(canWrite);
        options.CanRead.Should().Be(canRead);
    }

    [Theory]
    [InlineData("Local", false, "parameters", "parameters", false)]
    [InlineData("Local", true, "parameters", "parameters", false)]
    [InlineData("Local", true, "PARAMETERS", "parameters", false)]
    [InlineData("Local", true, "parameters", null, false)]
    [InlineData("Local", true, "parameters_local", "parameters", true)]
    [InlineData("Development", true, "parameters_local", "parameters", false)]
    public void BoltOptions_ForceRead_ShouldApplyOnlyWhenMainDatabaseDiffersFromBoltDatabase(string branch, bool forceRead, string mainDatabaseName, string? databaseName, bool canRead)
    {
        var options = new BoltOptions
        {
            Enable = true,
            Branch = branch,
            Server = string.Empty,
            ConnectionString = string.Empty,
            Environment = BiAppEnvironments.Development,
            ForceRead = forceRead,
            MainDatabaseName = mainDatabaseName,
            DatabaseName = databaseName
        };

        options.CanRead.Should().Be(canRead);
        options.BoltDatabaseName.Should().Be(databaseName ?? mainDatabaseName);
    }

    [Fact]
    public void BoltOptions_GetWriteDeniedMessageCode_ShouldRequireWriterSystemTenantAndBiDynamic()
    {
        var writer = new BoltOptions
        {
            Enable = true,
            Branch = BoltOptions.WriterBranch,
            Server = string.Empty,
            ConnectionString = string.Empty,
            Environment = BiAppEnvironments.Development
        };

        var reader = new BoltOptions
        {
            Enable = true,
            Branch = "Production",
            Server = string.Empty,
            ConnectionString = string.Empty,
            Environment = BiAppEnvironments.Production
        };

        var system = Ids.Customer.System.Id;
        var biDynamic = Ids.Application.BiDynamic.Id;

        writer.GetWriteDeniedMessageCode(system, biDynamic).Should().BeNull();
        writer.GetWriteDeniedMessageCode(system, Ids.Application.BiDynamicPortal.Id).Should().Be(BoltPermissions.SystemApplicationRequiredMessageCode);
        writer.GetWriteDeniedMessageCode(Guid.NewGuid(), biDynamic).Should().Be(BoltPermissions.SystemApplicationRequiredMessageCode);
        reader.GetWriteDeniedMessageCode(system, biDynamic).Should().Be(BoltPermissions.WriteNotAllowedMessageCode);
    }

    [Fact]
    public void BoltEntityComparer_ShouldIgnoreAuditColumnsAndDetectDataChanges()
    {
        using var context = CreateContext();

        var id = Guid.NewGuid();
        var source = new BoltTestEntity { Id = id, Name = "Name", Payload = [1, 2], CorrelationId = Guid.NewGuid(), Created = new DateOnly(2026, 1, 1), CreatedTime = new TimeOnly(10, 0), UpdatedBy = Guid.NewGuid() };
        var sameData = new BoltTestEntity { Id = id, Name = "Name", Payload = [1, 2], CorrelationId = Guid.NewGuid(), Created = new DateOnly(2026, 2, 2), CreatedTime = new TimeOnly(11, 0), UpdatedBy = Guid.NewGuid() };
        var changedName = new BoltTestEntity { Id = id, Name = "Other", Payload = [1, 2] };
        var changedPayload = new BoltTestEntity { Id = id, Name = "Name", Payload = [1, 3] };

        BoltEntityComparer.AreEqual(context, source, sameData).Should().BeTrue();
        BoltEntityComparer.AreEqual(context, source, changedName).Should().BeFalse();
        BoltEntityComparer.AreEqual(context, source, changedPayload).Should().BeFalse();
    }

    [Fact]
    public void AuditSuppressionScope_ShouldBeActiveOnlyInsideScope()
    {
        AuditSuppressionScope.IsSuppressed.Should().BeFalse();

        using (AuditSuppressionScope.Begin())
        {
            AuditSuppressionScope.IsSuppressed.Should().BeTrue();

            using (AuditSuppressionScope.Begin())
            {
                AuditSuppressionScope.IsSuppressed.Should().BeTrue();
            }

            AuditSuppressionScope.IsSuppressed.Should().BeTrue();
        }

        AuditSuppressionScope.IsSuppressed.Should().BeFalse();
    }

    [Fact]
    public async Task DeleteOrTombstone_ShouldAddMissingRecordOnceAsDeleted()
    {
        using var context = CreateContext();

        var entity = new BoltTestEntity { Id = Guid.NewGuid(), Name = "Card", Deleted = true };

        (await BoltExtensions.DeleteOrTombstone<BoltTestDbContext, BoltTestEntity>(null!, context, CorrelationContext.Empty, CreateWriterOptions(), 2, nameof(BoltTestDbContext.Entities), [entity], CancellationToken.None)).Should().BeTrue();

        await context.SaveChangesAsync();
        context.ChangeTracker.Clear();

        var stored = await context.Entities.AsNoTracking().SingleAsync();
        var transaction = await context.BoltTransactions.AsNoTracking().SingleAsync();

        stored.Deleted.Should().BeTrue();
        transaction.Delete.Should().BeTrue();
        transaction.Ids.Should().Be(entity.Id.ToString());

        var again = new BoltTestEntity { Id = entity.Id, Name = "Card", Deleted = true };

        (await BoltExtensions.DeleteOrTombstone<BoltTestDbContext, BoltTestEntity>(null!, context, CorrelationContext.Empty, CreateWriterOptions(), 2, nameof(BoltTestDbContext.Entities), [again], CancellationToken.None)).Should().BeFalse();
    }

    [Fact]
    public async Task Delete_ShouldWriteOnlyWhenRecordIsLiveInBolt()
    {
        using var context = CreateContext();

        var live = new BoltTestEntity { Id = Guid.NewGuid(), Name = "Live" };
        var deleted = new BoltTestEntity { Id = Guid.NewGuid(), Name = "Deleted", Deleted = true };

        context.Entities.AddRange(live, deleted);

        await context.SaveChangesAsync();
        context.ChangeTracker.Clear();

        IList<Guid> ids = [live.Id, deleted.Id, Guid.NewGuid()];

        (await BoltExtensions.Delete(null!, context, CorrelationContext.Empty, CreateWriterOptions(), 1, nameof(BoltTestDbContext.Entities), ids, CancellationToken.None)).Should().BeTrue();

        await context.SaveChangesAsync();
        context.ChangeTracker.Clear();

        (await context.Entities.AsNoTracking().CountAsync(e => e.Deleted)).Should().Be(2);
        (await context.Entities.AsNoTracking().CountAsync()).Should().Be(2);
        (await context.BoltTransactions.AsNoTracking().SingleAsync()).Ids.Should().Be(live.Id.ToString());

        (await BoltExtensions.Delete(null!, context, CorrelationContext.Empty, CreateWriterOptions(), 1, nameof(BoltTestDbContext.Entities), ids, CancellationToken.None)).Should().BeFalse();
    }

    [Fact]
    public async Task AddOrUpdate_ShouldCompareMoreRowsThanOneChunk()
    {
        using var context = CreateContext();

        var entities = Enumerable.Range(0, BoltExtensions.ExistingRowsQueryChunkSize * 2 + 5)
            .Select(i => new BoltTestEntity { Id = Guid.NewGuid(), Name = $"Name {i}" })
            .ToList();

        (await BoltExtensions.AddOrUpdate<BoltTestDbContext, BoltTestEntity>(null!, context, CorrelationContext.Empty, CreateWriterOptions(), 1, nameof(BoltTestDbContext.Entities), entities, CancellationToken.None)).Should().BeTrue();

        await context.SaveChangesAsync();
        context.ChangeTracker.Clear();

        var same = entities.Select(e => new BoltTestEntity { Id = e.Id, Name = e.Name }).ToList();

        (await BoltExtensions.AddOrUpdate<BoltTestDbContext, BoltTestEntity>(null!, context, CorrelationContext.Empty, CreateWriterOptions(), 1, nameof(BoltTestDbContext.Entities), same, CancellationToken.None)).Should().BeFalse();

        same[^1].Name = "Changed";

        (await BoltExtensions.AddOrUpdate<BoltTestDbContext, BoltTestEntity>(null!, context, CorrelationContext.Empty, CreateWriterOptions(), 1, nameof(BoltTestDbContext.Entities), same, CancellationToken.None)).Should().BeTrue();
    }

    [Fact]
    public async Task AddOrUpdate_ShouldMergeRowsAlreadyTrackedInTheSameRequest()
    {
        using var context = CreateContext();

        var id = Guid.NewGuid();

        (await BoltExtensions.AddOrUpdate<BoltTestDbContext, BoltTestEntity>(null!, context, CorrelationContext.Empty, CreateWriterOptions(), 1, nameof(BoltTestDbContext.Entities), [new BoltTestEntity { Id = id, Name = "First" }], CancellationToken.None)).Should().BeTrue();

        var duplicate = new BoltTestEntity { Id = id, Name = "Second" };

        (await BoltExtensions.AddOrUpdate<BoltTestDbContext, BoltTestEntity>(null!, context, CorrelationContext.Empty, CreateWriterOptions(), 2, nameof(BoltTestDbContext.Entities), [duplicate], CancellationToken.None)).Should().BeFalse();
        (await BoltExtensions.AddOrUpdate<BoltTestDbContext, BoltTestEntity>(null!, context, CorrelationContext.Empty, CreateWriterOptions(), 3, nameof(BoltTestDbContext.Entities), duplicate, CancellationToken.None)).Should().BeFalse();

        await context.SaveChangesAsync();
        context.ChangeTracker.Clear();

        (await context.Entities.AsNoTracking().SingleAsync()).Name.Should().Be("Second");
        (await context.BoltTransactions.AsNoTracking().CountAsync()).Should().Be(1);
    }

    [Fact]
    public async Task AddOrUpdate_ShouldWriteTrackedUnchangedRowWhenItChanges()
    {
        using var context = CreateContext();

        var stored = new BoltTestEntity { Id = Guid.NewGuid(), Name = "Old" };

        context.Entities.Add(stored);

        await context.SaveChangesAsync();

        var changed = new BoltTestEntity { Id = stored.Id, Name = "New" };

        (await BoltExtensions.AddOrUpdate<BoltTestDbContext, BoltTestEntity>(null!, context, CorrelationContext.Empty, CreateWriterOptions(), 1, nameof(BoltTestDbContext.Entities), [changed], CancellationToken.None)).Should().BeTrue();

        await context.SaveChangesAsync();
        context.ChangeTracker.Clear();

        (await context.Entities.AsNoTracking().SingleAsync()).Name.Should().Be("New");
        (await context.BoltTransactions.AsNoTracking().SingleAsync()).Ids.Should().Be(stored.Id.ToString());
    }

    [Fact]
    public async Task Delete_ShouldDoNothingWhenNotWriter()
    {
        using var context = CreateContext();

        var writer = CreateWriterOptions();

        writer.Branch = "Local";

        IList<Guid> ids = [Guid.NewGuid()];

        (await BoltExtensions.Delete(null!, context, CorrelationContext.Empty, writer, 1, nameof(BoltTestDbContext.Entities), ids, CancellationToken.None)).Should().BeFalse();
        context.ChangeTracker.Entries().Should().BeEmpty();
    }

    [Fact]
    public async Task AddOrUpdate_ShouldWriteBoltLocalPropertiesEmptyAndIgnoreTheirChanges()
    {
        using var context = CreateContext();

        var source = new BoltSecretEntity { Id = Guid.NewGuid(), Name = "Client", Secret = "dev-secret", Url = "https://dev", Port = 1883 };

        (await BoltExtensions.AddOrUpdate<BoltTestDbContext, BoltSecretEntity>(null!, context, CorrelationContext.Empty, CreateWriterOptions(), 1, nameof(BoltTestDbContext.Secrets), source, CancellationToken.None)).Should().BeTrue();

        await context.SaveChangesAsync();
        context.ChangeTracker.Clear();

        var stored = await context.Secrets.AsNoTracking().SingleAsync();

        stored.Name.Should().Be("Client");
        stored.Secret.Should().BeEmpty();
        stored.Url.Should().BeNull();
        stored.Port.Should().BeNull();
        source.Secret.Should().Be("dev-secret");
        source.Url.Should().Be("https://dev");
        source.Port.Should().Be(1883);

        var secretChanged = new BoltSecretEntity { Id = source.Id, Name = "Client", Secret = "other-secret", Url = "https://other", Port = 8883 };

        (await BoltExtensions.AddOrUpdate<BoltTestDbContext, BoltSecretEntity>(null!, context, CorrelationContext.Empty, CreateWriterOptions(), 1, nameof(BoltTestDbContext.Secrets), [secretChanged], CancellationToken.None)).Should().BeFalse();

        var nameChanged = new BoltSecretEntity { Id = source.Id, Name = "Renamed", Secret = "other-secret" };

        (await BoltExtensions.AddOrUpdate<BoltTestDbContext, BoltSecretEntity>(null!, context, CorrelationContext.Empty, CreateWriterOptions(), 1, nameof(BoltTestDbContext.Secrets), [nameChanged], CancellationToken.None)).Should().BeTrue();

        await context.SaveChangesAsync();
        context.ChangeTracker.Clear();

        (await context.Secrets.AsNoTracking().SingleAsync()).Secret.Should().BeEmpty();
    }

    [Fact]
    public async Task DeleteOrTombstone_ShouldWriteBoltLocalPropertiesEmpty()
    {
        using var context = CreateContext();

        var entity = new BoltSecretEntity { Id = Guid.NewGuid(), Name = "Client", Secret = "dev-secret", Deleted = true };

        (await BoltExtensions.DeleteOrTombstone<BoltTestDbContext, BoltSecretEntity>(null!, context, CorrelationContext.Empty, CreateWriterOptions(), 1, nameof(BoltTestDbContext.Secrets), entity, CancellationToken.None)).Should().BeTrue();

        await context.SaveChangesAsync();
        context.ChangeTracker.Clear();

        (await context.Secrets.AsNoTracking().SingleAsync()).Secret.Should().BeEmpty();
        entity.Secret.Should().Be("dev-secret");
    }

    [Fact]
    public void BoltLocalProperties_ShouldKeepLocalValuesAndBeIgnoredByComparer()
    {
        using var context = CreateContext();

        var local = new BoltSecretEntity { Id = Guid.NewGuid(), Name = "Client", Secret = "prod-secret", Url = "https://prod", Port = 8883 };
        var fromBolt = new BoltSecretEntity { Id = local.Id, Name = "Client", Secret = string.Empty };

        BoltEntityComparer.AreEqual(context, fromBolt, local).Should().BeTrue();

        fromBolt.Name = "Renamed";

        BoltLocalProperties.KeepLocalValues(local, fromBolt);

        fromBolt.Name.Should().Be("Renamed");
        fromBolt.Secret.Should().Be("prod-secret");
        fromBolt.Url.Should().Be("https://prod");
        fromBolt.Port.Should().Be(8883);
    }

    private static BoltOptions CreateWriterOptions() => new()
    {
        Enable = true,
        Branch = BoltOptions.WriterBranch,
        Server = string.Empty,
        ConnectionString = string.Empty,
        Environment = BiAppEnvironments.Development
    };

    [Fact]
    public async Task Pending_transactions_skip_last_and_follow_created_sort_order()
    {
        await using var context = CreateContext();

        var day = new DateOnly(2026, 11, 27);
        var last = NewTransaction(day, new TimeOnly(10, 0, 0, 500), 1);
        var sameSecond = NewTransaction(day, new TimeOnly(10, 0, 0, 100), 2);
        var later = NewTransaction(day, new TimeOnly(10, 0, 1), 1);
        var earlier = NewTransaction(day, new TimeOnly(9, 59, 59), 3);
        var nextDay = NewTransaction(day.AddDays(1), new TimeOnly(8, 0), 0);

        context.BoltTransactions.AddRange(last, sameSecond, later, earlier, nextDay);

        await context.SaveChangesAsync();

        var pending = await BoltTransactionQueries.Pending(context.BoltTransactions.AsNoTracking(), last).ToListAsync();
        var all = await BoltTransactionQueries.Pending(context.BoltTransactions.AsNoTracking(), null).ToListAsync();

        pending.Select(x => x.Id).Should().Equal(later.Id, sameSecond.Id, nextDay.Id);
        all.Select(x => x.Id).Should().Equal(last.Id, later.Id, sameSecond.Id, earlier.Id, nextDay.Id);
    }

    private static BoltTransaction NewTransaction(DateOnly created, TimeOnly createdTime, int sortOrder) => new()
    {
        Id = Guid.NewGuid(),
        TableName = "Entities",
        Created = created,
        CreatedTime = createdTime,
        SortOrder = sortOrder
    };

    private static BoltTestDbContext CreateContext()
    {
        var options = new DbContextOptionsBuilder<BoltTestDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;

        return new BoltTestDbContext(options);
    }

    [Table("BOLT_TEST", Schema = "dbo")]
    private sealed class BoltTestEntity : BaseEntity
    {
        [Column("NAME")]
        public string? Name { get; set; }

        [Column("PAYLOAD")]
        public byte[]? Payload { get; set; }
    }

    [Table("BOLT_SECRET_TEST", Schema = "dbo")]
    private sealed class BoltSecretEntity : BaseEntity
    {
        [Column("NAME")]
        public string? Name { get; set; }

        [BoltLocal]
        [Column("SECRET")]
        public required string Secret { get; set; }

        [BoltLocal]
        [Column("URL")]
        public string? Url { get; set; }

        [BoltLocal]
        [Column("PORT")]
        public int? Port { get; set; }
    }

    private sealed class BoltTestDbContext : DbContext
    {
        public BoltTestDbContext(DbContextOptions<BoltTestDbContext> options) : base(options)
        {
        }

        public DbSet<BoltTestEntity> Entities => Set<BoltTestEntity>();

        public DbSet<BoltSecretEntity> Secrets => Set<BoltSecretEntity>();

        public DbSet<BoltTransaction> BoltTransactions => Set<BoltTransaction>();
    }
}
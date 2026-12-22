using BiUM.Bolt.Database;
using BiUM.Bolt.Database.Entities;
using BiUM.Bolt.Interceptors;
using BiUM.Bolt.Services;
using BiUM.Contract.Models;
using BiUM.Core.Authorization;
using BiUM.Core.Common.Configs;
using BiUM.Core.Constants;
using BiUM.Infrastructure.Common.Models;
using BiUM.Specialized.Database;
using BiUM.Specialized.Interceptors;
using BiUM.Tests.Helpers;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using System.ComponentModel.DataAnnotations.Schema;
using Xunit;

namespace BiUM.Tests.Bolt;

public sealed class BoltEntityServiceTests
{
    private static readonly Guid LanguageId = Guid.NewGuid();

    private static ServiceProvider BuildProvider(Guid tenantId, string branch = BoltOptions.WriterBranch)
    {
        var correlation = new TestCorrelationContextProvider
        {
            Context = CorrelationTestHelper.CreateBpmnLike(tenantId, Ids.Application.BiDynamic.Id)
        };
        var mainName = Guid.NewGuid().ToString("N");
        var boltName = Guid.NewGuid().ToString("N");

        return BiUMServiceFactory.BuildInMemory(correlation, Guid.NewGuid().ToString("N"), services =>
        {
            services.AddSingleton(Options.Create(new BoltOptions
            {
                Enable = true,
                Branch = branch,
                Server = string.Empty,
                ConnectionString = string.Empty,
                Environment = BiAppEnvironments.Development
            }));
            services.AddScoped<BoltEntitySaveChangesInterceptor>();
            services.AddScoped(sp => new EntityTestContext(sp, new DbContextOptionsBuilder<EntityTestContext>().UseInMemoryDatabase(mainName).Options, sp.GetRequiredService<EntitySaveChangesInterceptor>()));
            services.AddScoped(sp => new EntityTestBoltContext(sp, new DbContextOptionsBuilder<EntityTestBoltContext>().UseInMemoryDatabase(boltName).Options, sp.GetRequiredService<BoltEntitySaveChangesInterceptor>()));
            services.AddScoped<IDbContext>(sp => sp.GetRequiredService<EntityTestContext>());
            services.AddScoped<IBaseBoltDbContext>(sp => sp.GetRequiredService<EntityTestBoltContext>());
            services.AddScoped<IBoltEntityService, BoltEntityService>();
        }, registerRealTranslation: true);
    }

    private static async Task<TestDefinition> SeedAsync(IServiceProvider sp, Guid tenantId, bool deleted = false, params string[] texts)
    {
        var context = sp.GetRequiredService<EntityTestContext>();
        var definition = new TestDefinition { Id = Guid.NewGuid(), TenantId = tenantId, Name = "Def", Deleted = deleted };

        context.Definitions.Add(definition);

        foreach (var text in texts)
        {
            context.DefinitionTranslations.Add(new TestDefinitionTranslation { RecordId = definition.Id, Column = "Name", LanguageId = Guid.NewGuid(), Translation = text });
        }

        await context.SaveChangesAsync();

        return definition;
    }

    [Fact]
    public async Task GetIdsAsync_returns_only_system_rows_including_deleted()
    {
        await using var sp = BuildProvider(Ids.Customer.System.Id);
        using var scope = sp.CreateScope();

        var system = await SeedAsync(scope.ServiceProvider, Ids.Customer.System.Id);
        var deleted = await SeedAsync(scope.ServiceProvider, Ids.Customer.System.Id, deleted: true);
        _ = await SeedAsync(scope.ServiceProvider, Guid.NewGuid());

        var ids = await scope.ServiceProvider.GetRequiredService<IBoltEntityService>().GetIdsAsync<TestDefinition>(CancellationToken.None);

        ids.Should().BeEquivalentTo([system.Id, deleted.Id]);
    }

    [Fact]
    public async Task PushAsync_writes_entity_and_translations_and_removes_stale_translations()
    {
        await using var sp = BuildProvider(Ids.Customer.System.Id);
        using var scope = sp.CreateScope();

        var definition = await SeedAsync(scope.ServiceProvider, Ids.Customer.System.Id, false, "a", "b");
        var bolt = scope.ServiceProvider.GetRequiredService<EntityTestBoltContext>();
        var stale = new TestDefinitionTranslation { RecordId = definition.Id, Column = "Name", LanguageId = LanguageId, Translation = "old" };

        bolt.DefinitionTranslations.Add(stale);
        await bolt.SaveChangesAsync();
        bolt.ChangeTracker.Clear();

        var response = await scope.ServiceProvider.GetRequiredService<IBoltEntityService>().PushAsync<TestDefinition, TestDefinitionTranslation>(definition.Id, CancellationToken.None);

        response.Success.Should().BeTrue();
        (await bolt.Definitions.AsNoTracking().SingleAsync()).Id.Should().Be(definition.Id);
        (await bolt.DefinitionTranslations.AsNoTracking().Select(x => x.Translation).ToListAsync()).Should().BeEquivalentTo(["a", "b"]);
        (await bolt.BoltTransactions.AsNoTracking().Select(x => x.TableName).ToListAsync()).Should().Contain([nameof(EntityTestContext.Definitions), nameof(EntityTestContext.DefinitionTranslations)]);
    }

    [Fact]
    public async Task PushAsync_rejects_non_system_records()
    {
        await using var sp = BuildProvider(Ids.Customer.System.Id);
        using var scope = sp.CreateScope();

        var definition = await SeedAsync(scope.ServiceProvider, Guid.NewGuid());

        var response = await scope.ServiceProvider.GetRequiredService<IBoltEntityService>().PushAsync<TestDefinition>(definition.Id, CancellationToken.None);

        response.Success.Should().BeFalse();
        response.Messages.Should().Contain(m => m.Message.Contains(BoltEntityService.SystemRecordRequiredMessageCode));
        (await scope.ServiceProvider.GetRequiredService<EntityTestBoltContext>().Definitions.AnyAsync()).Should().BeFalse();
    }

    [Fact]
    public async Task PushAsync_is_denied_outside_the_writer()
    {
        await using var sp = BuildProvider(Ids.Customer.System.Id, "Local");
        using var scope = sp.CreateScope();

        var definition = await SeedAsync(scope.ServiceProvider, Ids.Customer.System.Id);

        var response = await scope.ServiceProvider.GetRequiredService<IBoltEntityService>().PushAsync<TestDefinition>(definition.Id, CancellationToken.None);

        response.Success.Should().BeFalse();
        response.Messages.Should().Contain(m => m.Message.Contains(BoltPermissions.WriteNotAllowedMessageCode));
    }

    [Fact]
    public async Task PushAsync_sends_deleted_record_as_tombstone()
    {
        await using var sp = BuildProvider(Ids.Customer.System.Id);
        using var scope = sp.CreateScope();

        var definition = await SeedAsync(scope.ServiceProvider, Ids.Customer.System.Id, true, "a");
        var bolt = scope.ServiceProvider.GetRequiredService<EntityTestBoltContext>();

        _ = await scope.ServiceProvider.GetRequiredService<IBoltEntityService>().PushAsync<TestDefinition, TestDefinitionTranslation>(definition.Id, CancellationToken.None);

        var row = await bolt.Definitions.IgnoreQueryFilters().AsNoTracking().SingleAsync();

        row.Deleted.Should().BeTrue();
        (await bolt.DefinitionTranslations.AnyAsync()).Should().BeFalse();
        (await bolt.BoltTransactions.AsNoTracking().AnyAsync(x => x.Delete)).Should().BeTrue();
    }

    [Fact]
    public async Task PushTreeAsync_sends_root_with_descendants_and_removes_missing_nodes()
    {
        await using var sp = BuildProvider(Ids.Customer.System.Id);
        using var scope = sp.CreateScope();

        var context = scope.ServiceProvider.GetRequiredService<EntityTestContext>();
        var bolt = scope.ServiceProvider.GetRequiredService<EntityTestBoltContext>();
        var root = new TestNode { Id = Guid.NewGuid(), TenantId = Ids.Customer.System.Id };
        var child = new TestNode { Id = Guid.NewGuid(), TenantId = Ids.Customer.System.Id, ParentId = root.Id };
        var grandChild = new TestNode { Id = Guid.NewGuid(), TenantId = Ids.Customer.System.Id, ParentId = child.Id };
        var otherRoot = new TestNode { Id = Guid.NewGuid(), TenantId = Ids.Customer.System.Id };

        context.Nodes.AddRange(root, child, grandChild, otherRoot);
        await context.SaveChangesAsync();

        var removed = new TestNode { Id = Guid.NewGuid(), TenantId = Ids.Customer.System.Id, ParentId = root.Id };

        bolt.Nodes.Add(removed);
        await bolt.SaveChangesAsync();
        bolt.ChangeTracker.Clear();

        var service = scope.ServiceProvider.GetRequiredService<IBoltEntityService>();

        (await service.GetRootIdsAsync<TestNode>(CancellationToken.None)).Should().BeEquivalentTo([root.Id, otherRoot.Id]);

        _ = await service.PushTreeAsync<TestNode>(root.Id, CancellationToken.None);

        var live = await bolt.Nodes.AsNoTracking().Select(x => x.Id).ToListAsync();

        live.Should().BeEquivalentTo([root.Id, child.Id, grandChild.Id]);
        (await bolt.Nodes.IgnoreQueryFilters().AsNoTracking().SingleAsync(x => x.Id == removed.Id)).Deleted.Should().BeTrue();
    }

    [Fact]
    public async Task PushWithChildrenAsync_sends_parent_and_children_and_tombstones_deleted_children()
    {
        await using var sp = BuildProvider(Ids.Customer.System.Id);
        using var scope = sp.CreateScope();

        var definition = await SeedAsync(scope.ServiceProvider, Ids.Customer.System.Id);
        var context = scope.ServiceProvider.GetRequiredService<EntityTestContext>();
        var bolt = scope.ServiceProvider.GetRequiredService<EntityTestBoltContext>();
        var line = new TestDefinitionLine { Id = Guid.NewGuid(), DefinitionId = definition.Id };
        var deletedLine = new TestDefinitionLine { Id = Guid.NewGuid(), DefinitionId = definition.Id, Deleted = true };

        context.DefinitionLines.AddRange(line, deletedLine);
        await context.SaveChangesAsync();

        _ = await scope.ServiceProvider.GetRequiredService<IBoltEntityService>()
            .PushWithChildrenAsync<TestDefinition, TestDefinitionLine>(definition.Id, x => x.DefinitionId, CancellationToken.None);

        (await bolt.Definitions.AsNoTracking().SingleAsync()).Id.Should().Be(definition.Id);
        (await bolt.DefinitionLines.AsNoTracking().Select(x => x.Id).ToListAsync()).Should().Equal(line.Id);
        (await bolt.DefinitionLines.IgnoreQueryFilters().AsNoTracking().SingleAsync(x => x.Id == deletedLine.Id)).Deleted.Should().BeTrue();
    }

    [Fact]
    public async Task PushBatchAsync_writes_live_and_tombstoned_records_with_translations_in_one_group()
    {
        await using var sp = BuildProvider(Ids.Customer.System.Id);
        using var scope = sp.CreateScope();

        var first = await SeedAsync(scope.ServiceProvider, Ids.Customer.System.Id, false, "a");
        var second = await SeedAsync(scope.ServiceProvider, Ids.Customer.System.Id, false, "b", "c");
        var deleted = await SeedAsync(scope.ServiceProvider, Ids.Customer.System.Id, true, "d");
        var bolt = scope.ServiceProvider.GetRequiredService<EntityTestBoltContext>();
        var stale = new TestDefinitionTranslation { RecordId = deleted.Id, Column = "Name", LanguageId = LanguageId, Translation = "old" };

        bolt.DefinitionTranslations.Add(stale);
        await bolt.SaveChangesAsync();
        bolt.ChangeTracker.Clear();

        var response = await scope.ServiceProvider.GetRequiredService<IBoltEntityService>()
            .PushBatchAsync<TestDefinition, TestDefinitionTranslation>([first.Id, second.Id, deleted.Id], CancellationToken.None);

        response.Success.Should().BeTrue();
        (await bolt.Definitions.AsNoTracking().Select(x => x.Id).ToListAsync()).Should().BeEquivalentTo([first.Id, second.Id]);
        (await bolt.Definitions.IgnoreQueryFilters().AsNoTracking().SingleAsync(x => x.Id == deleted.Id)).Deleted.Should().BeTrue();
        (await bolt.DefinitionTranslations.AsNoTracking().Select(x => x.Translation).ToListAsync()).Should().BeEquivalentTo(["a", "b", "c"]);
        (await bolt.BoltTransactions.AsNoTracking().Where(x => x.TableName == nameof(EntityTestContext.Definitions) && !x.Delete).SingleAsync()).Ids!.Split(';').Should().BeEquivalentTo([first.Id.ToString(), second.Id.ToString()]);
    }

    [Fact]
    public async Task PushBatchAsync_rejects_chunk_with_non_system_record()
    {
        await using var sp = BuildProvider(Ids.Customer.System.Id);
        using var scope = sp.CreateScope();

        var system = await SeedAsync(scope.ServiceProvider, Ids.Customer.System.Id);
        var other = await SeedAsync(scope.ServiceProvider, Guid.NewGuid());

        var response = await scope.ServiceProvider.GetRequiredService<IBoltEntityService>().PushBatchAsync<TestDefinition>([system.Id, other.Id], CancellationToken.None);

        response.Success.Should().BeFalse();
        (await scope.ServiceProvider.GetRequiredService<EntityTestBoltContext>().Definitions.AnyAsync()).Should().BeFalse();
    }

    [Fact]
    public async Task PushTreeBatchAsync_sends_every_root_subtree_and_removes_missing_nodes()
    {
        await using var sp = BuildProvider(Ids.Customer.System.Id);
        using var scope = sp.CreateScope();

        var context = scope.ServiceProvider.GetRequiredService<EntityTestContext>();
        var bolt = scope.ServiceProvider.GetRequiredService<EntityTestBoltContext>();
        var root = new TestNode { Id = Guid.NewGuid(), TenantId = Ids.Customer.System.Id };
        var child = new TestNode { Id = Guid.NewGuid(), TenantId = Ids.Customer.System.Id, ParentId = root.Id };
        var deletedRoot = new TestNode { Id = Guid.NewGuid(), TenantId = Ids.Customer.System.Id, Deleted = true };
        var deletedRootChild = new TestNode { Id = Guid.NewGuid(), TenantId = Ids.Customer.System.Id, ParentId = deletedRoot.Id };

        context.Nodes.AddRange(root, child, deletedRoot, deletedRootChild);
        await context.SaveChangesAsync();

        var removed = new TestNode { Id = Guid.NewGuid(), TenantId = Ids.Customer.System.Id, ParentId = root.Id };

        bolt.Nodes.Add(removed);
        await bolt.SaveChangesAsync();
        bolt.ChangeTracker.Clear();

        var response = await scope.ServiceProvider.GetRequiredService<IBoltEntityService>().PushTreeBatchAsync<TestNode>([root.Id, deletedRoot.Id], CancellationToken.None);

        response.Success.Should().BeTrue();
        (await bolt.Nodes.AsNoTracking().Select(x => x.Id).ToListAsync()).Should().BeEquivalentTo([root.Id, child.Id]);
        (await bolt.Nodes.IgnoreQueryFilters().AsNoTracking().Where(x => x.Deleted).Select(x => x.Id).ToListAsync()).Should().BeEquivalentTo([deletedRoot.Id, deletedRootChild.Id, removed.Id]);
    }

    [Fact]
    public async Task PushWithChildrenBatchAsync_sends_parents_and_children()
    {
        await using var sp = BuildProvider(Ids.Customer.System.Id);
        using var scope = sp.CreateScope();

        var first = await SeedAsync(scope.ServiceProvider, Ids.Customer.System.Id);
        var deleted = await SeedAsync(scope.ServiceProvider, Ids.Customer.System.Id, deleted: true);
        var context = scope.ServiceProvider.GetRequiredService<EntityTestContext>();
        var bolt = scope.ServiceProvider.GetRequiredService<EntityTestBoltContext>();
        var line = new TestDefinitionLine { Id = Guid.NewGuid(), DefinitionId = first.Id };
        var orphanedLine = new TestDefinitionLine { Id = Guid.NewGuid(), DefinitionId = deleted.Id };

        context.DefinitionLines.AddRange(line, orphanedLine);
        await context.SaveChangesAsync();

        var response = await scope.ServiceProvider.GetRequiredService<IBoltEntityService>()
            .PushWithChildrenBatchAsync<TestDefinition, TestDefinitionLine>([first.Id, deleted.Id], x => x.DefinitionId, CancellationToken.None);

        response.Success.Should().BeTrue();
        (await bolt.Definitions.AsNoTracking().Select(x => x.Id).ToListAsync()).Should().Equal(first.Id);
        (await bolt.DefinitionLines.AsNoTracking().Select(x => x.Id).ToListAsync()).Should().Equal(line.Id);
        (await bolt.DefinitionLines.IgnoreQueryFilters().AsNoTracking().SingleAsync(x => x.Id == orphanedLine.Id)).Deleted.Should().BeTrue();
    }

    private static IBoltPushSource DefinitionSource(IServiceProvider sp)
    {
        return new BoltEntityPushSource<TestDefinition, TestDefinitionTranslation>(
            sp.GetRequiredService<IBoltEntityService>(),
            new BoltEntityPushSourceDefinition<TestDefinition>("Definitions", 1));
    }

    [Fact]
    public async Task Compare_reports_new_record_without_writing_to_bolt()
    {
        await using var sp = BuildProvider(Ids.Customer.System.Id);
        using var scope = sp.CreateScope();

        var definition = await SeedAsync(scope.ServiceProvider, Ids.Customer.System.Id, false, "a");
        var bolt = scope.ServiceProvider.GetRequiredService<EntityTestBoltContext>();

        var (item, table) = await BoltCompareEngine.CompareAsync(DefinitionSource(scope.ServiceProvider), definition.Id, CancellationToken.None);

        table.Should().Be(nameof(EntityTestContext.Definitions));
        item.Should().NotBeNull();
        item!.Kind.Should().Be(BoltCompareKinds.New);
        item.RootName.Should().Be("Def");
        item.Entries.Select(e => e.Table).Should().BeEquivalentTo([nameof(EntityTestContext.Definitions), nameof(EntityTestContext.DefinitionTranslations)]);
        (await bolt.Definitions.IgnoreQueryFilters().AnyAsync()).Should().BeFalse();
        (await bolt.BoltTransactions.AnyAsync()).Should().BeFalse();
    }

    [Fact]
    public async Task Compare_reports_changed_columns_and_nothing_after_push()
    {
        await using var sp = BuildProvider(Ids.Customer.System.Id);

        TestDefinition definition;

        using (var scope = sp.CreateScope())
        {
            definition = await SeedAsync(scope.ServiceProvider, Ids.Customer.System.Id);

            _ = await DefinitionSource(scope.ServiceProvider).PushAsync(definition.Id, CancellationToken.None);
        }

        using (var scope = sp.CreateScope())
        {
            var context = scope.ServiceProvider.GetRequiredService<EntityTestContext>();
            var row = await context.Definitions.SingleAsync(x => x.Id == definition.Id);

            row.Name = "Changed";
            await context.SaveChangesAsync();
        }

        using (var scope = sp.CreateScope())
        {
            var (changed, _) = await BoltCompareEngine.CompareAsync(DefinitionSource(scope.ServiceProvider), definition.Id, CancellationToken.None);

            changed!.Kind.Should().Be(BoltCompareKinds.Changed);
            changed.Entries.Should().ContainSingle();
            changed.Entries[0].Kind.Should().Be(BoltDryRunChangeKinds.Update);
            changed.Entries[0].Columns.Should().ContainSingle(c => c.Name == nameof(TestDefinition.Name) && c.DevValue == "Changed" && c.BoltValue == "Def");
        }

        using (var scope = sp.CreateScope())
        {
            _ = await DefinitionSource(scope.ServiceProvider).PushAsync(definition.Id, CancellationToken.None);
        }

        using (var scope = sp.CreateScope())
        {
            var (same, _) = await BoltCompareEngine.CompareAsync(DefinitionSource(scope.ServiceProvider), definition.Id, CancellationToken.None);

            same.Should().BeNull();
        }
    }

    [Fact]
    public async Task FindBoltOnly_returns_only_bolt_roots_missing_in_dev()
    {
        await using var sp = BuildProvider(Ids.Customer.System.Id);
        using var scope = sp.CreateScope();

        var definition = await SeedAsync(scope.ServiceProvider, Ids.Customer.System.Id);
        var bolt = scope.ServiceProvider.GetRequiredService<EntityTestBoltContext>();
        var orphan = new TestDefinition { Id = Guid.NewGuid(), TenantId = Ids.Customer.System.Id, Name = "Orphan" };
        var deletedOrphan = new TestDefinition { Id = Guid.NewGuid(), TenantId = Ids.Customer.System.Id, Name = "Gone", Deleted = true };
        var orphanNode = new TestNode { Id = Guid.NewGuid(), TenantId = Ids.Customer.System.Id };
        var orphanChild = new TestNode { Id = Guid.NewGuid(), TenantId = Ids.Customer.System.Id, ParentId = orphanNode.Id };

        bolt.Definitions.AddRange(new TestDefinition { Id = definition.Id, TenantId = Ids.Customer.System.Id, Name = "Def" }, orphan, deletedOrphan);
        bolt.Nodes.AddRange(orphanNode, orphanChild);
        await bolt.SaveChangesAsync();
        bolt.ChangeTracker.Clear();

        var source = DefinitionSource(scope.ServiceProvider);
        var definitions = await BoltCompareEngine.FindBoltOnlyAsync(scope.ServiceProvider, source, nameof(EntityTestContext.Definitions), CancellationToken.None);
        var nodes = await BoltCompareEngine.FindBoltOnlyAsync(scope.ServiceProvider, source, nameof(EntityTestContext.Nodes), CancellationToken.None);
        var subtree = await BoltCompareEngine.CollectBoltSubtreeAsync(scope.ServiceProvider, nameof(EntityTestContext.Nodes), orphanNode.Id, CancellationToken.None);

        definitions.Should().ContainSingle(i => i.RootId == orphan.Id && i.Kind == BoltCompareKinds.BoltOnly && i.RootName == "Orphan");
        nodes.Select(i => i.RootId).Should().Equal(orphanNode.Id);
        subtree.Should().BeEquivalentTo([orphanNode.Id, orphanChild.Id]);
    }

    [Fact]
    public async Task Bolt_context_save_is_rejected_during_dry_run()
    {
        await using var sp = BuildProvider(Ids.Customer.System.Id);
        using var scope = sp.CreateScope();

        var bolt = scope.ServiceProvider.GetRequiredService<EntityTestBoltContext>();

        using var dryRun = BoltDryRunScope.Begin(Guid.NewGuid());

        bolt.Definitions.Add(new TestDefinition { Id = Guid.NewGuid(), TenantId = Ids.Customer.System.Id });

        var act = () => bolt.SaveChangesAsync();

        await act.Should().ThrowAsync<InvalidOperationException>();
    }

    [Theory]
    [InlineData("Energy.Tracking", "energytracking")]
    [InlineData("energy/tracking", "energytracking")]
    [InlineData("/api/device/callguard/", "devicecallguard")]
    [InlineData("Device.CallGuard", "devicecallguard")]
    [InlineData("Configuration", "configuration")]
    [InlineData(null, "")]
    public void ServiceKey_normalizes_domain_and_root_path(string? value, string expected)
    {
        BoltServiceKey.Normalize(value).Should().Be(expected);
    }

    [Table("TEST_NODE", Schema = "dbo")]
    public sealed class TestNode : TenantBaseEntity
    {
        [Column("PARENT_ID")]
        public Guid? ParentId { get; set; }
    }

    [Table("TEST_DEFINITION_LINE", Schema = "dbo")]
    public sealed class TestDefinitionLine : BaseEntity
    {
        [Column("DEFINITION_ID")]
        public Guid DefinitionId { get; set; }
    }

    [Table("TEST_DEFINITION", Schema = "dbo")]
    public sealed class TestDefinition : TenantBaseEntity
    {
        [Column("NAME")]
        public string? Name { get; set; }
    }

    [Table("TEST_DEFINITION_TRANSLATION", Schema = "dbo")]
    public sealed class TestDefinitionTranslation : TranslationBaseEntity;

    public class EntityTestContext : BaseDbContext
    {
        public EntityTestContext(IServiceProvider serviceProvider, DbContextOptions<EntityTestContext> options, EntitySaveChangesInterceptor interceptor)
            : base(serviceProvider, options, interceptor)
        {
        }

        protected EntityTestContext(IServiceProvider serviceProvider, DbContextOptions<EntityTestBoltContext> options, BoltEntitySaveChangesInterceptor interceptor)
            : base(serviceProvider, options, interceptor)
        {
        }

        public DbSet<TestDefinition> Definitions => Set<TestDefinition>();

        public DbSet<TestDefinitionTranslation> DefinitionTranslations => Set<TestDefinitionTranslation>();

        public DbSet<TestDefinitionLine> DefinitionLines => Set<TestDefinitionLine>();

        public DbSet<TestNode> Nodes => Set<TestNode>();
    }

    public sealed class EntityTestBoltContext : EntityTestContext, IBaseBoltDbContext
    {
        private readonly BoltOptions _boltOptions;
        private readonly CorrelationContext _correlationContext;

        public EntityTestBoltContext(IServiceProvider serviceProvider, DbContextOptions<EntityTestBoltContext> options, BoltEntitySaveChangesInterceptor interceptor)
            : base(serviceProvider, options, interceptor)
        {
            _boltOptions = serviceProvider.GetRequiredService<IOptions<BoltOptions>>().Value;
            _correlationContext = serviceProvider.GetRequiredService<ICorrelationContextProvider>().Get() ?? CorrelationContext.Empty;
        }

        public DbSet<BoltTransaction> BoltTransactions => Set<BoltTransaction>();

        public Task<bool> AddOrUpdate<TEntity>(int order, string name, TEntity entity, CancellationToken cancellationToken)
            where TEntity : IEntity => this.AddOrUpdate(this, _correlationContext, _boltOptions, order, name, entity, cancellationToken);

        public Task<bool> AddOrUpdate<TEntity>(int order, string name, IList<TEntity> entities, CancellationToken cancellationToken)
            where TEntity : IEntity => this.AddOrUpdate(this, _correlationContext, _boltOptions, order, name, entities, cancellationToken);

        public Task<bool> Delete<TEntity>(int order, string name, TEntity entity, CancellationToken cancellationToken)
            where TEntity : IEntity => this.Delete(this, _correlationContext, _boltOptions, order, name, entity, cancellationToken);

        public Task<bool> Delete(int order, string name, Guid id, CancellationToken cancellationToken)
            => this.Delete(this, _correlationContext, _boltOptions, order, name, id, cancellationToken);

        public Task<bool> Delete<TEntity>(int order, string name, IList<TEntity> entities, CancellationToken cancellationToken)
            where TEntity : IEntity => this.Delete(this, _correlationContext, _boltOptions, order, name, entities, cancellationToken);

        public Task<bool> Delete(int order, string name, IList<Guid> ids, CancellationToken cancellationToken)
            => this.Delete(this, _correlationContext, _boltOptions, order, name, ids, cancellationToken);

        public Task<bool> DeleteOrTombstone<TEntity>(int order, string name, IList<TEntity> entities, CancellationToken cancellationToken)
            where TEntity : IEntity => this.DeleteOrTombstone(this, _correlationContext, _boltOptions, order, name, entities, cancellationToken);
    }
}
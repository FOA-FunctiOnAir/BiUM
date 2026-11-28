using BiUM.Bolt.Database;
using BiUM.Bolt.Database.Entities;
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
        response.Messages.Should().Contain(m => m.Message.Contains(BoltOptions.WriteNotAllowedMessageCode));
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
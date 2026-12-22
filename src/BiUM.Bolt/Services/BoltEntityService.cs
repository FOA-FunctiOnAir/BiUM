using BiUM.Bolt.Database;
using BiUM.Contract.Models.Api;
using BiUM.Core.Common.Configs;
using BiUM.Core.Constants;
using BiUM.Core.MessageBroker;
using BiUM.Infrastructure.Common.Models;
using BiUM.Specialized.Common;
using BiUM.Specialized.Database;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Linq.Expressions;
using System.Threading;
using System.Threading.Tasks;

namespace BiUM.Bolt.Services;

public interface IBoltEntityService
{
    Task<IReadOnlyList<Guid>> GetIdsAsync<TEntity>(CancellationToken cancellationToken)
        where TEntity : class, IEntity;

    Task<ApiResponse> PushAsync<TEntity>(Guid id, CancellationToken cancellationToken)
        where TEntity : class, IEntity;

    Task<ApiResponse> PushAsync<TEntity, TTranslation>(Guid id, CancellationToken cancellationToken)
        where TEntity : class, IEntity
        where TTranslation : TranslationBaseEntity;

    Task<IReadOnlyList<Guid>> GetRootIdsAsync<TEntity>(CancellationToken cancellationToken)
        where TEntity : class, IEntity;

    Task<ApiResponse> PushTreeAsync<TEntity>(Guid rootId, CancellationToken cancellationToken)
        where TEntity : class, IEntity;

    Task<ApiResponse> PushWithChildrenAsync<TEntity, TChild>(Guid id, Expression<Func<TChild, Guid>> parentKey, CancellationToken cancellationToken)
        where TEntity : class, IEntity
        where TChild : class, IEntity;

    Task<ApiResponse> PushBatchAsync<TEntity>(IReadOnlyList<Guid> ids, CancellationToken cancellationToken)
        where TEntity : class, IEntity;

    Task<ApiResponse> PushBatchAsync<TEntity, TTranslation>(IReadOnlyList<Guid> ids, CancellationToken cancellationToken)
        where TEntity : class, IEntity
        where TTranslation : TranslationBaseEntity;

    Task<ApiResponse> PushTreeBatchAsync<TEntity>(IReadOnlyList<Guid> rootIds, CancellationToken cancellationToken)
        where TEntity : class, IEntity;

    Task<ApiResponse> PushWithChildrenBatchAsync<TEntity, TChild>(IReadOnlyList<Guid> ids, Expression<Func<TChild, Guid>> parentKey, CancellationToken cancellationToken)
        where TEntity : class, IEntity
        where TChild : class, IEntity;

    Task DeleteAfterCommitAsync<TEntity>(Guid id)
        where TEntity : class, IEntity;
}

public sealed class BoltEntityService : SpecializedBase, IBoltEntityService
{
    public const string SystemRecordRequiredMessageCode = "bolt_system_record_required";

    private const string ParentIdProperty = "ParentId";

    private static readonly ConcurrentDictionary<(Type Context, Type Entity), string> DbSetNames = new();

    private readonly IServiceProvider _serviceProvider;
    private readonly BoltOptions _boltOptions;

    public BoltEntityService(IServiceProvider serviceProvider) : base(serviceProvider)
    {
        _serviceProvider = serviceProvider;
        _boltOptions = serviceProvider.GetRequiredService<IOptions<BoltOptions>>().Value;
    }

    private DbContext Context => (DbContext)_serviceProvider.GetRequiredService<IDbContext>();

    private IBaseBoltDbContext? BoltContext => _serviceProvider.GetService<IBaseBoltDbContext>();

    public async Task<IReadOnlyList<Guid>> GetIdsAsync<TEntity>(CancellationToken cancellationToken)
        where TEntity : class, IEntity
    {
        return await SystemRows(Context.Set<TEntity>().IgnoreQueryFilters().AsNoTracking())
            .OrderBy(x => x.Id)
            .Select(x => x.Id)
            .ToListAsync(cancellationToken);
    }

    public Task<ApiResponse> PushAsync<TEntity>(Guid id, CancellationToken cancellationToken)
        where TEntity : class, IEntity
    {
        return PushCoreAsync<TEntity, TranslationBaseEntity>(id, false, cancellationToken);
    }

    public Task<ApiResponse> PushAsync<TEntity, TTranslation>(Guid id, CancellationToken cancellationToken)
        where TEntity : class, IEntity
        where TTranslation : TranslationBaseEntity
    {
        return PushCoreAsync<TEntity, TTranslation>(id, true, cancellationToken);
    }

    public Task DeleteAfterCommitAsync<TEntity>(Guid id)
        where TEntity : class, IEntity
    {
        var boltContext = BoltContext;

        if (boltContext is null || _boltOptions.GetWriteDeniedMessageCode(CorrelationContext.TenantId, CorrelationContext.ApplicationId) is not null)
        {
            return Task.CompletedTask;
        }

        var name = GetDbSetName<TEntity>(boltContext);

        return AfterCommitEventScope.RunAfterCommitAsync(async () =>
        {
            if (await boltContext.Delete(1, name, new List<Guid> { id }, CancellationToken.None))
            {
                await boltContext.SaveChangesAsync(CancellationToken.None);
            }
        });
    }

    private async Task<ApiResponse> PushCoreAsync<TEntity, TTranslation>(Guid id, bool withTranslations, CancellationToken cancellationToken)
        where TEntity : class, IEntity
        where TTranslation : TranslationBaseEntity
    {
        var response = new ApiResponse();

        if (await GetWritableBoltContextAsync(response, cancellationToken) is not { } boltContext)
        {
            return response;
        }

        var entity = await Context.Set<TEntity>().IgnoreQueryFilters().AsNoTracking().FirstOrDefaultAsync(x => x.Id == id, cancellationToken);

        if (entity is null)
        {
            return response;
        }

        if (!await IsSystemRecordAsync(entity, response, cancellationToken))
        {
            return response;
        }

        var name = GetDbSetName<TEntity>(boltContext);
        var deleted = entity is IBaseEntity { Deleted: true };

        if (deleted)
        {
            await boltContext.DeleteOrTombstone(1, name, new List<TEntity> { entity }, cancellationToken);
        }
        else
        {
            await boltContext.AddOrUpdate(1, name, entity, cancellationToken);
        }

        if (withTranslations)
        {
            var translationName = GetDbSetName<TTranslation>(boltContext);

            var translations = deleted
                ? []
                : await Context.Set<TTranslation>().AsNoTracking().Where(x => x.RecordId == id).ToListAsync(cancellationToken);
            var translationIds = translations.Select(x => x.Id).ToList();

            var removedTranslationIds = await ((DbContext)boltContext).Set<TTranslation>().IgnoreQueryFilters().AsNoTracking()
                .Where(x => x.RecordId == id)
                .Select(x => x.Id)
                .ToListAsync(cancellationToken);

            removedTranslationIds = removedTranslationIds.Except(translationIds).ToList();

            await boltContext.AddOrUpdate(2, translationName, translations, cancellationToken);
            await boltContext.Delete(3, translationName, removedTranslationIds, cancellationToken);
        }

        await boltContext.SaveChangesAsync(cancellationToken);

        return response;
    }

    public async Task<IReadOnlyList<Guid>> GetRootIdsAsync<TEntity>(CancellationToken cancellationToken)
        where TEntity : class, IEntity
    {
        return await SystemRows(Context.Set<TEntity>().IgnoreQueryFilters().AsNoTracking())
            .Where(x => EF.Property<Guid?>(x, ParentIdProperty) == null)
            .OrderBy(x => x.Id)
            .Select(x => x.Id)
            .ToListAsync(cancellationToken);
    }

    public async Task<ApiResponse> PushTreeAsync<TEntity>(Guid rootId, CancellationToken cancellationToken)
        where TEntity : class, IEntity
    {
        var response = new ApiResponse();

        if (await GetWritableBoltContextAsync(response, cancellationToken) is not { } boltContext)
        {
            return response;
        }

        var root = await Context.Set<TEntity>().IgnoreQueryFilters().AsNoTracking().FirstOrDefaultAsync(x => x.Id == rootId, cancellationToken);

        if (root is null)
        {
            return response;
        }

        if (!await IsSystemRecordAsync(root, response, cancellationToken))
        {
            return response;
        }

        var devIds = await GetSubtreeIdsAsync(SystemRows(Context.Set<TEntity>().IgnoreQueryFilters().AsNoTracking()), rootId, cancellationToken);
        var boltIds = await GetSubtreeIdsAsync(((DbContext)boltContext).Set<TEntity>().IgnoreQueryFilters().AsNoTracking(), rootId, cancellationToken);

        var rows = new List<TEntity>(devIds.Count);

        foreach (var chunk in devIds.Chunk(Database.Extensions.ExistingRowsQueryChunkSize))
        {
            rows.AddRange(await Context.Set<TEntity>().IgnoreQueryFilters().AsNoTracking().Where(x => chunk.Contains(x.Id)).ToListAsync(cancellationToken));
        }

        var name = GetDbSetName<TEntity>(boltContext);
        var rootDeleted = root is IBaseEntity { Deleted: true };
        var live = rootDeleted ? [] : rows.Where(x => x is not IBaseEntity { Deleted: true }).ToList();
        var deleted = rows.Except(live).ToList();

        await boltContext.AddOrUpdate(1, name, live, cancellationToken);
        await boltContext.DeleteOrTombstone(2, name, deleted, cancellationToken);
        await boltContext.Delete(3, name, boltIds.Except(devIds).ToList(), cancellationToken);

        await boltContext.SaveChangesAsync(cancellationToken);

        return response;
    }

    public async Task<ApiResponse> PushWithChildrenAsync<TEntity, TChild>(Guid id, Expression<Func<TChild, Guid>> parentKey, CancellationToken cancellationToken)
        where TEntity : class, IEntity
        where TChild : class, IEntity
    {
        var response = new ApiResponse();

        if (await GetWritableBoltContextAsync(response, cancellationToken) is not { } boltContext)
        {
            return response;
        }

        var entity = await Context.Set<TEntity>().IgnoreQueryFilters().AsNoTracking().FirstOrDefaultAsync(x => x.Id == id, cancellationToken);

        if (entity is null)
        {
            return response;
        }

        if (!await IsSystemRecordAsync(entity, response, cancellationToken))
        {
            return response;
        }

        var parentProperty = ((MemberExpression)parentKey.Body).Member.Name;

        var children = await Context.Set<TChild>().IgnoreQueryFilters().AsNoTracking()
            .Where(x => EF.Property<Guid>(x, parentProperty) == id)
            .ToListAsync(cancellationToken);
        var childIds = children.Select(x => x.Id).ToList();

        var boltChildIds = await ((DbContext)boltContext).Set<TChild>().IgnoreQueryFilters().AsNoTracking()
            .Where(x => EF.Property<Guid>(x, parentProperty) == id)
            .Select(x => x.Id)
            .ToListAsync(cancellationToken);

        var name = GetDbSetName<TEntity>(boltContext);
        var childName = GetDbSetName<TChild>(boltContext);
        var entityDeleted = entity is IBaseEntity { Deleted: true };
        var liveChildren = entityDeleted ? [] : children.Where(x => x is not IBaseEntity { Deleted: true }).ToList();

        if (entityDeleted)
        {
            await boltContext.DeleteOrTombstone(1, name, new List<TEntity> { entity }, cancellationToken);
        }
        else
        {
            await boltContext.AddOrUpdate(1, name, entity, cancellationToken);
        }

        await boltContext.AddOrUpdate(2, childName, liveChildren, cancellationToken);
        await boltContext.DeleteOrTombstone(3, childName, children.Except(liveChildren).ToList(), cancellationToken);
        await boltContext.Delete(4, childName, boltChildIds.Except(childIds).ToList(), cancellationToken);

        await boltContext.SaveChangesAsync(cancellationToken);

        return response;
    }

    public Task<ApiResponse> PushBatchAsync<TEntity>(IReadOnlyList<Guid> ids, CancellationToken cancellationToken)
        where TEntity : class, IEntity
    {
        return PushCoreBatchAsync<TEntity, TranslationBaseEntity>(ids, false, cancellationToken);
    }

    public Task<ApiResponse> PushBatchAsync<TEntity, TTranslation>(IReadOnlyList<Guid> ids, CancellationToken cancellationToken)
        where TEntity : class, IEntity
        where TTranslation : TranslationBaseEntity
    {
        return PushCoreBatchAsync<TEntity, TTranslation>(ids, true, cancellationToken);
    }

    public async Task<ApiResponse> PushTreeBatchAsync<TEntity>(IReadOnlyList<Guid> rootIds, CancellationToken cancellationToken)
        where TEntity : class, IEntity
    {
        var response = new ApiResponse();

        if (await GetWritableBoltContextAsync(response, cancellationToken) is not { } boltContext)
        {
            return response;
        }

        var roots = await LoadByIdsAsync(Context.Set<TEntity>().IgnoreQueryFilters().AsNoTracking(), rootIds, cancellationToken);

        if (roots.Count == 0)
        {
            return response;
        }

        if (!await AreSystemRecordsAsync(roots, response, cancellationToken))
        {
            return response;
        }

        var devLinks = await LoadTreeLinksAsync(SystemRows(Context.Set<TEntity>().IgnoreQueryFilters().AsNoTracking()), cancellationToken);
        var boltLinks = await LoadTreeLinksAsync(((DbContext)boltContext).Set<TEntity>().IgnoreQueryFilters().AsNoTracking(), cancellationToken);

        var underDeletedRoot = new Dictionary<Guid, bool>();
        var devIds = new List<Guid>();
        var boltIds = new HashSet<Guid>();

        foreach (var root in roots)
        {
            var rootDeleted = root is IBaseEntity { Deleted: true };

            foreach (var id in GetSubtreeIds(devLinks, root.Id))
            {
                if (underDeletedRoot.TryAdd(id, rootDeleted))
                {
                    devIds.Add(id);
                }
            }

            boltIds.UnionWith(GetSubtreeIds(boltLinks, root.Id));
        }

        var rows = await LoadByIdsAsync(Context.Set<TEntity>().IgnoreQueryFilters().AsNoTracking(), devIds, cancellationToken);

        var name = GetDbSetName<TEntity>(boltContext);
        var live = rows.Where(x => !underDeletedRoot[x.Id] && x is not IBaseEntity { Deleted: true }).ToList();
        var deleted = rows.Except(live).ToList();

        boltIds.ExceptWith(devIds);

        await boltContext.AddOrUpdate(1, name, live, cancellationToken);
        await boltContext.DeleteOrTombstone(2, name, deleted, cancellationToken);
        await boltContext.Delete(3, name, boltIds.ToList(), cancellationToken);

        await boltContext.SaveChangesAsync(cancellationToken);

        return response;
    }

    public async Task<ApiResponse> PushWithChildrenBatchAsync<TEntity, TChild>(IReadOnlyList<Guid> ids, Expression<Func<TChild, Guid>> parentKey, CancellationToken cancellationToken)
        where TEntity : class, IEntity
        where TChild : class, IEntity
    {
        var response = new ApiResponse();

        if (await GetWritableBoltContextAsync(response, cancellationToken) is not { } boltContext)
        {
            return response;
        }

        var entities = await LoadByIdsAsync(Context.Set<TEntity>().IgnoreQueryFilters().AsNoTracking(), ids, cancellationToken);

        if (entities.Count == 0)
        {
            return response;
        }

        if (!await AreSystemRecordsAsync(entities, response, cancellationToken))
        {
            return response;
        }

        var parentProperty = ((MemberExpression)parentKey.Body).Member.Name;
        var getParentId = parentKey.Compile();
        var parentIds = entities.Select(x => x.Id).ToList();

        var children = await Context.Set<TChild>().IgnoreQueryFilters().AsNoTracking()
            .Where(x => parentIds.Contains(EF.Property<Guid>(x, parentProperty)))
            .ToListAsync(cancellationToken);
        var childIds = children.Select(x => x.Id).ToHashSet();

        var boltChildIds = await ((DbContext)boltContext).Set<TChild>().IgnoreQueryFilters().AsNoTracking()
            .Where(x => parentIds.Contains(EF.Property<Guid>(x, parentProperty)))
            .Select(x => x.Id)
            .ToListAsync(cancellationToken);

        var name = GetDbSetName<TEntity>(boltContext);
        var childName = GetDbSetName<TChild>(boltContext);
        var liveEntities = entities.Where(x => x is not IBaseEntity { Deleted: true }).ToList();
        var deletedEntities = entities.Except(liveEntities).ToList();
        var deletedParentIds = deletedEntities.Select(x => x.Id).ToHashSet();
        var liveChildren = children.Where(x => !deletedParentIds.Contains(getParentId(x)) && x is not IBaseEntity { Deleted: true }).ToList();

        await boltContext.AddOrUpdate(1, name, liveEntities, cancellationToken);
        await boltContext.DeleteOrTombstone(1, name, deletedEntities, cancellationToken);
        await boltContext.AddOrUpdate(2, childName, liveChildren, cancellationToken);
        await boltContext.DeleteOrTombstone(3, childName, children.Except(liveChildren).ToList(), cancellationToken);
        await boltContext.Delete(4, childName, boltChildIds.Where(x => !childIds.Contains(x)).ToList(), cancellationToken);

        await boltContext.SaveChangesAsync(cancellationToken);

        return response;
    }

    private async Task<ApiResponse> PushCoreBatchAsync<TEntity, TTranslation>(IReadOnlyList<Guid> ids, bool withTranslations, CancellationToken cancellationToken)
        where TEntity : class, IEntity
        where TTranslation : TranslationBaseEntity
    {
        var response = new ApiResponse();

        if (await GetWritableBoltContextAsync(response, cancellationToken) is not { } boltContext)
        {
            return response;
        }

        var entities = await LoadByIdsAsync(Context.Set<TEntity>().IgnoreQueryFilters().AsNoTracking(), ids, cancellationToken);

        if (entities.Count == 0)
        {
            return response;
        }

        if (!await AreSystemRecordsAsync(entities, response, cancellationToken))
        {
            return response;
        }

        var name = GetDbSetName<TEntity>(boltContext);
        var live = entities.Where(x => x is not IBaseEntity { Deleted: true }).ToList();
        var deleted = entities.Except(live).ToList();

        await boltContext.AddOrUpdate(1, name, live, cancellationToken);
        await boltContext.DeleteOrTombstone(1, name, deleted, cancellationToken);

        if (withTranslations)
        {
            var translationName = GetDbSetName<TTranslation>(boltContext);
            var recordIds = entities.Select(x => x.Id).ToList();
            var liveIds = live.Select(x => x.Id).ToList();

            var translations = liveIds.Count == 0
                ? []
                : await Context.Set<TTranslation>().AsNoTracking().Where(x => liveIds.Contains(x.RecordId)).ToListAsync(cancellationToken);
            var translationIds = translations.Select(x => x.Id).ToHashSet();

            var boltTranslationIds = await ((DbContext)boltContext).Set<TTranslation>().IgnoreQueryFilters().AsNoTracking()
                .Where(x => recordIds.Contains(x.RecordId))
                .Select(x => x.Id)
                .ToListAsync(cancellationToken);

            await boltContext.AddOrUpdate(2, translationName, translations, cancellationToken);
            await boltContext.Delete(3, translationName, boltTranslationIds.Where(x => !translationIds.Contains(x)).ToList(), cancellationToken);
        }

        await boltContext.SaveChangesAsync(cancellationToken);

        return response;
    }

    private static async Task<List<TEntity>> LoadByIdsAsync<TEntity>(IQueryable<TEntity> query, IReadOnlyList<Guid> ids, CancellationToken cancellationToken)
        where TEntity : class, IEntity
    {
        var result = new List<TEntity>(ids.Count);

        foreach (var chunk in ids.Distinct().Chunk(Database.Extensions.ExistingRowsQueryChunkSize))
        {
            result.AddRange(await query.Where(x => chunk.Contains(x.Id)).ToListAsync(cancellationToken));
        }

        return result;
    }

    private async Task<bool> AreSystemRecordsAsync<TEntity>(IEnumerable<TEntity> entities, ApiResponse response, CancellationToken cancellationToken)
        where TEntity : class, IEntity
    {
        foreach (var entity in entities)
        {
            if (!await IsSystemRecordAsync(entity, response, cancellationToken))
            {
                return false;
            }
        }

        return true;
    }

    private async Task<IBaseBoltDbContext?> GetWritableBoltContextAsync(ApiResponse response, CancellationToken cancellationToken)
    {
        var deniedMessageCode = _boltOptions.GetWriteDeniedMessageCode(CorrelationContext.TenantId, CorrelationContext.ApplicationId);
        var boltContext = BoltContext;

        if (deniedMessageCode is null && boltContext is not null)
        {
            return boltContext;
        }

        await AddMessage(response, deniedMessageCode ?? BoltPermissions.WriteNotAllowedMessageCode, cancellationToken);

        return null;
    }

    private async Task<bool> IsSystemRecordAsync(IEntity entity, ApiResponse response, CancellationToken cancellationToken)
    {
        if (entity is not ITenantBaseEntity tenantEntity || tenantEntity.TenantId == Ids.Customer.System.Id)
        {
            return true;
        }

        await AddMessage(response, SystemRecordRequiredMessageCode, cancellationToken);

        return false;
    }

    private static async Task<List<Guid>> GetSubtreeIdsAsync<TEntity>(IQueryable<TEntity> query, Guid rootId, CancellationToken cancellationToken)
        where TEntity : class, IEntity
    {
        return GetSubtreeIds(await LoadTreeLinksAsync(query, cancellationToken), rootId);
    }

    private static async Task<TreeLinks> LoadTreeLinksAsync<TEntity>(IQueryable<TEntity> query, CancellationToken cancellationToken)
        where TEntity : class, IEntity
    {
        var links = await query
            .Select(x => new { x.Id, ParentId = EF.Property<Guid?>(x, ParentIdProperty) })
            .ToListAsync(cancellationToken);

        return new TreeLinks(
            links.Select(x => x.Id).ToHashSet(),
            links.Where(x => x.ParentId.HasValue).ToLookup(x => x.ParentId!.Value, x => x.Id));
    }

    private static List<Guid> GetSubtreeIds(TreeLinks links, Guid rootId)
    {
        var result = new List<Guid>();

        if (links.Ids.Contains(rootId))
        {
            result.Add(rootId);
        }

        var queue = new Queue<Guid>();

        queue.Enqueue(rootId);

        while (queue.Count > 0)
        {
            foreach (var child in links.ChildrenByParent[queue.Dequeue()])
            {
                result.Add(child);
                queue.Enqueue(child);
            }
        }

        return result;
    }

    private sealed record TreeLinks(HashSet<Guid> Ids, ILookup<Guid, Guid> ChildrenByParent);

    private static IQueryable<TEntity> SystemRows<TEntity>(IQueryable<TEntity> query)
        where TEntity : class, IEntity
    {
        if (!typeof(ITenantBaseEntity).IsAssignableFrom(typeof(TEntity)))
        {
            return query;
        }

        var systemId = Ids.Customer.System.Id;

        return query.Where(x => EF.Property<Guid>(x, nameof(ITenantBaseEntity.TenantId)) == systemId);
    }

    private static string GetDbSetName<TEntity>(IBaseBoltDbContext boltContext)
    {
        return DbSetNames.GetOrAdd((boltContext.GetType(), typeof(TEntity)), static key =>
        {
            var property = key.Context.GetProperties()
                .FirstOrDefault(p => p.PropertyType == typeof(DbSet<>).MakeGenericType(key.Entity));

            return property?.Name ?? throw new InvalidOperationException($"{key.Context.Name} has no DbSet<{key.Entity.Name}> property.");
        });
    }
}

public sealed record BoltEntityPushSourceDefinition<TEntity>(string Name, int Order);

public sealed record BoltChildPushSourceDefinition<TEntity, TChild>(string Name, int Order, Expression<Func<TChild, Guid>> ParentKey);

public sealed class BoltTreePushSource<TEntity> : IBoltPushSource
    where TEntity : class, IEntity
{
    private readonly IBoltEntityService _service;
    private readonly BoltEntityPushSourceDefinition<TEntity> _definition;

    public BoltTreePushSource(IBoltEntityService service, BoltEntityPushSourceDefinition<TEntity> definition)
    {
        _service = service;
        _definition = definition;
    }

    public string Name => _definition.Name;

    public int Order => _definition.Order;

    public int BatchSize => IBoltPushSource.DefaultBatchSize;

    public Task<IReadOnlyList<Guid>> GetIdsAsync(CancellationToken cancellationToken) => _service.GetRootIdsAsync<TEntity>(cancellationToken);

    public Task<ApiResponse> PushAsync(Guid id, CancellationToken cancellationToken) => _service.PushTreeAsync<TEntity>(id, cancellationToken);

    public Task<ApiResponse> PushBatchAsync(IReadOnlyList<Guid> ids, CancellationToken cancellationToken) => _service.PushTreeBatchAsync<TEntity>(ids, cancellationToken);
}

public sealed class BoltChildPushSource<TEntity, TChild> : IBoltPushSource
    where TEntity : class, IEntity
    where TChild : class, IEntity
{
    private readonly IBoltEntityService _service;
    private readonly BoltChildPushSourceDefinition<TEntity, TChild> _definition;

    public BoltChildPushSource(IBoltEntityService service, BoltChildPushSourceDefinition<TEntity, TChild> definition)
    {
        _service = service;
        _definition = definition;
    }

    public string Name => _definition.Name;

    public int Order => _definition.Order;

    public int BatchSize => IBoltPushSource.DefaultBatchSize;

    public Task<IReadOnlyList<Guid>> GetIdsAsync(CancellationToken cancellationToken) => _service.GetIdsAsync<TEntity>(cancellationToken);

    public Task<ApiResponse> PushAsync(Guid id, CancellationToken cancellationToken) => _service.PushWithChildrenAsync<TEntity, TChild>(id, _definition.ParentKey, cancellationToken);

    public Task<ApiResponse> PushBatchAsync(IReadOnlyList<Guid> ids, CancellationToken cancellationToken) => _service.PushWithChildrenBatchAsync<TEntity, TChild>(ids, _definition.ParentKey, cancellationToken);
}

public sealed class BoltEntityPushSource<TEntity> : IBoltPushSource
    where TEntity : class, IEntity
{
    private readonly IBoltEntityService _service;
    private readonly BoltEntityPushSourceDefinition<TEntity> _definition;

    public BoltEntityPushSource(IBoltEntityService service, BoltEntityPushSourceDefinition<TEntity> definition)
    {
        _service = service;
        _definition = definition;
    }

    public string Name => _definition.Name;

    public int Order => _definition.Order;

    public int BatchSize => IBoltPushSource.DefaultBatchSize;

    public Task<IReadOnlyList<Guid>> GetIdsAsync(CancellationToken cancellationToken) => _service.GetIdsAsync<TEntity>(cancellationToken);

    public Task<ApiResponse> PushAsync(Guid id, CancellationToken cancellationToken) => _service.PushAsync<TEntity>(id, cancellationToken);

    public Task<ApiResponse> PushBatchAsync(IReadOnlyList<Guid> ids, CancellationToken cancellationToken) => _service.PushBatchAsync<TEntity>(ids, cancellationToken);
}

public sealed class BoltEntityPushSource<TEntity, TTranslation> : IBoltPushSource
    where TEntity : class, IEntity
    where TTranslation : TranslationBaseEntity
{
    private readonly IBoltEntityService _service;
    private readonly BoltEntityPushSourceDefinition<TEntity> _definition;

    public BoltEntityPushSource(IBoltEntityService service, BoltEntityPushSourceDefinition<TEntity> definition)
    {
        _service = service;
        _definition = definition;
    }

    public string Name => _definition.Name;

    public int Order => _definition.Order;

    public int BatchSize => IBoltPushSource.DefaultBatchSize;

    public Task<IReadOnlyList<Guid>> GetIdsAsync(CancellationToken cancellationToken) => _service.GetIdsAsync<TEntity>(cancellationToken);

    public Task<ApiResponse> PushAsync(Guid id, CancellationToken cancellationToken) => _service.PushAsync<TEntity, TTranslation>(id, cancellationToken);

    public Task<ApiResponse> PushBatchAsync(IReadOnlyList<Guid> ids, CancellationToken cancellationToken) => _service.PushBatchAsync<TEntity, TTranslation>(ids, cancellationToken);
}
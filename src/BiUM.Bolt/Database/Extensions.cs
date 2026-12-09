using BiUM.Bolt.Database.Entities;
using BiUM.Contract.Models;
using BiUM.Core.Common.Configs;
using BiUM.Infrastructure.Common.Models;
using BiUM.Specialized.Database;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;

namespace BiUM.Bolt.Database;

public static class Extensions
{
    // M-4 + M-5: shared PropertyInfo cache for DbContext DbSet lookups by name.
    internal static readonly ConcurrentDictionary<(Type, string), PropertyInfo?> BoltExtensionsPropertyCache = new();

    public const int ExistingRowsQueryChunkSize = 1000;

    public static async Task<bool> AddOrUpdate<TDbContext, TEntity>(
        this IBaseBoltDbContext boltDomainDbContext,
        TDbContext dbContext,
        CorrelationContext correlationContext,
        BoltOptions boltOptions,
        int order,
        string name,
        TEntity entity,
        CancellationToken cancellationToken)
        where TDbContext : DbContext
        where TEntity : IEntity
    {
        if (boltOptions is null || !boltOptions.CanWrite)
        {
            return false;
        }

        if (entity is null)
        {
            return false;
        }

        entity = BoltLocalProperties.ForBolt(dbContext, entity);

        if (BoltExtensionsPropertyCache.GetOrAdd((dbContext.GetType(), name), static key => key.Item1.GetProperty(key.Item2))?.GetValue(dbContext) is not IQueryable<IEntity> linqQuery)
        {
            return false;
        }

        var dryRun = BoltDryRunScope.Current;

        dryRun?.ObserveRoot(order, name, entity);

        if (dryRun is null && GetTrackedEntries(dbContext).TryGetValue((entity.GetType(), entity.Id), out var trackedEntry))
        {
            if (!MergeIntoTracked(trackedEntry, entity))
            {
                return false;
            }

            _ = dbContext.Add(new BoltTransaction
            {
                TableName = name,
                Ids = entity.Id.ToString(),
                Delete = false,
                SortOrder = order
            });

            return true;
        }

        var existEntity = await linqQuery.IgnoreQueryFilters().AsNoTracking().Where(x => x.Id == entity.Id).ToListAsync(cancellationToken);

        if (existEntity.Count != 0 && BoltEntityComparer.AreEqual(dbContext, entity, existEntity[0]))
        {
            return false;
        }

        if (dryRun is not null)
        {
            dryRun.Add(existEntity.Count != 0
                ? new BoltDryRunChange(order, name, entity.Id, BoltDryRunChangeKinds.Update, BoltEntityComparer.GetDifferences(dbContext, entity, existEntity[0]))
                : new BoltDryRunChange(order, name, entity.Id, BoltDryRunChangeKinds.Add, []));

            return true;
        }

        _ = existEntity.Count != 0 ? dbContext.Update(entity) : dbContext.Add(entity);

        var boltTransaction = new BoltTransaction
        {
            TableName = name,
            Ids = entity.Id.ToString(),
            Delete = false,
            SortOrder = order
        };

        _ = dbContext.Add(boltTransaction);

        return true;
    }

    public static async Task<bool> AddOrUpdate<TDbContext, TEntity>(
        this IBaseBoltDbContext boltDomainDbContext,
        TDbContext dbContext,
        CorrelationContext correlationContext,
        BoltOptions boltOptions,
        int order,
        string name,
        IList<TEntity> entities,
        CancellationToken cancellationToken)
        where TDbContext : DbContext
        where TEntity : IEntity
    {
        if (boltOptions is null || !boltOptions.CanWrite)
        {
            return false;
        }

        if (entities is null || entities.Count == 0)
        {
            return false;
        }

        if (BoltExtensionsPropertyCache.GetOrAdd((dbContext.GetType(), name), static key => key.Item1.GetProperty(key.Item2))?.GetValue(dbContext) is not IQueryable<IEntity> linqQuery)
        {
            return false;
        }

        var changedIds = new List<Guid>();
        var dryRun = BoltDryRunScope.Current;
        var trackedEntries = dryRun is null ? GetTrackedEntries(dbContext) : null;

        foreach (var chunk in entities.DistinctBy(e => e.Id).Select(e => BoltLocalProperties.ForBolt(dbContext, e)).Chunk(ExistingRowsQueryChunkSize))
        {
            var existEntityMap = await LoadExistingAsync(linqQuery, [.. chunk.Select(e => e.Id)], cancellationToken);

            foreach (var entity in chunk)
            {
                dryRun?.ObserveRoot(order, name, entity);

                if (trackedEntries is not null && trackedEntries.TryGetValue((entity.GetType(), entity.Id), out var trackedEntry))
                {
                    if (MergeIntoTracked(trackedEntry, entity))
                    {
                        changedIds.Add(entity.Id);
                    }

                    continue;
                }

                if (!existEntityMap.TryGetValue(entity.Id, out var existEntity))
                {
                    if (dryRun is not null)
                    {
                        dryRun.Add(new BoltDryRunChange(order, name, entity.Id, BoltDryRunChangeKinds.Add, []));
                    }
                    else
                    {
                        _ = dbContext.Add(entity);
                    }

                    changedIds.Add(entity.Id);

                    continue;
                }

                if (BoltEntityComparer.AreEqual(dbContext, entity, existEntity))
                {
                    continue;
                }

                if (dryRun is not null)
                {
                    dryRun.Add(new BoltDryRunChange(order, name, entity.Id, BoltDryRunChangeKinds.Update, BoltEntityComparer.GetDifferences(dbContext, entity, existEntity)));
                }
                else
                {
                    _ = dbContext.Update(entity);
                }

                changedIds.Add(entity.Id);
            }
        }

        if (changedIds.Count == 0)
        {
            return false;
        }

        if (dryRun is not null)
        {
            return true;
        }

        var boltTransaction = new BoltTransaction
        {
            TableName = name,
            Ids = string.Join(";", changedIds),
            Delete = false,
            SortOrder = order
        };

        _ = dbContext.Add(boltTransaction);

        return true;
    }

    private static Dictionary<(Type, Guid), EntityEntry> GetTrackedEntries(DbContext dbContext)
    {
        var result = new Dictionary<(Type, Guid), EntityEntry>();

        foreach (var entry in dbContext.ChangeTracker.Entries())
        {
            if (entry.State != EntityState.Detached && entry.Entity is IEntity tracked)
            {
                _ = result.TryAdd((entry.Metadata.ClrType, tracked.Id), entry);
            }
        }

        return result;
    }

    private static bool MergeIntoTracked(EntityEntry trackedEntry, object entity)
    {
        if (ReferenceEquals(trackedEntry.Entity, entity))
        {
            return false;
        }

        var alreadyPending = trackedEntry.State is EntityState.Added or EntityState.Modified;

        trackedEntry.CurrentValues.SetValues(entity);

        return !alreadyPending && trackedEntry.State == EntityState.Modified;
    }

    public static Task<bool> Delete<TDbContext, TEntity>(
        this IBaseBoltDbContext boltDomainDbContext,
        TDbContext dbContext,
        CorrelationContext correlationContext,
        BoltOptions boltOptions,
        int order,
        string name,
        TEntity entity,
        CancellationToken cancellationToken)
        where TDbContext : DbContext
        where TEntity : IEntity
    {
        return entity is null
            ? Task.FromResult(false)
            : DeleteCoreAsync(dbContext, boltOptions, order, name, [entity.Id], null, cancellationToken);
    }

    public static Task<bool> Delete<TDbContext>(
        this IBaseBoltDbContext boltDomainDbContext,
        TDbContext dbContext,
        CorrelationContext correlationContext,
        BoltOptions boltOptions,
        int order,
        string name,
        Guid id,
        CancellationToken cancellationToken)
        where TDbContext : DbContext
    {
        return id == Guid.Empty
            ? Task.FromResult(false)
            : DeleteCoreAsync(dbContext, boltOptions, order, name, [id], null, cancellationToken);
    }

    public static Task<bool> Delete<TDbContext, TEntity>(
        this IBaseBoltDbContext boltDomainDbContext,
        TDbContext dbContext,
        CorrelationContext correlationContext,
        BoltOptions boltOptions,
        int order,
        string name,
        IList<TEntity> entities,
        CancellationToken cancellationToken)
        where TDbContext : DbContext
        where TEntity : IEntity
    {
        return entities is null || entities.Count == 0
            ? Task.FromResult(false)
            : DeleteCoreAsync(dbContext, boltOptions, order, name, [.. entities.Select(e => e.Id)], null, cancellationToken);
    }

    public static Task<bool> Delete<TDbContext>(
        this IBaseBoltDbContext boltDomainDbContext,
        TDbContext dbContext,
        CorrelationContext correlationContext,
        BoltOptions boltOptions,
        int order,
        string name,
        IList<Guid> ids,
        CancellationToken cancellationToken)
        where TDbContext : DbContext
    {
        return ids is null || ids.Count == 0
            ? Task.FromResult(false)
            : DeleteCoreAsync(dbContext, boltOptions, order, name, [.. ids], null, cancellationToken);
    }

    public static Task<bool> DeleteOrTombstone<TDbContext, TEntity>(
        this IBaseBoltDbContext boltDomainDbContext,
        TDbContext dbContext,
        CorrelationContext correlationContext,
        BoltOptions boltOptions,
        int order,
        string name,
        TEntity entity,
        CancellationToken cancellationToken)
        where TDbContext : DbContext
        where TEntity : IEntity
    {
        return entity is null
            ? Task.FromResult(false)
            : DeleteCoreAsync(dbContext, boltOptions, order, name, [entity.Id], new Dictionary<Guid, IEntity> { [entity.Id] = BoltLocalProperties.ForBolt(dbContext, entity) }, cancellationToken);
    }

    public static Task<bool> DeleteOrTombstone<TDbContext, TEntity>(
        this IBaseBoltDbContext boltDomainDbContext,
        TDbContext dbContext,
        CorrelationContext correlationContext,
        BoltOptions boltOptions,
        int order,
        string name,
        IList<TEntity> entities,
        CancellationToken cancellationToken)
        where TDbContext : DbContext
        where TEntity : IEntity
    {
        if (entities is null || entities.Count == 0)
        {
            return Task.FromResult(false);
        }

        var tombstones = entities.DistinctBy(e => e.Id).ToDictionary(e => e.Id, e => (IEntity)BoltLocalProperties.ForBolt(dbContext, e));

        return DeleteCoreAsync(dbContext, boltOptions, order, name, [.. tombstones.Keys], tombstones, cancellationToken);
    }

    private static async Task<bool> DeleteCoreAsync<TDbContext>(
        TDbContext dbContext,
        BoltOptions boltOptions,
        int order,
        string name,
        IReadOnlyCollection<Guid> ids,
        IReadOnlyDictionary<Guid, IEntity>? tombstones,
        CancellationToken cancellationToken)
        where TDbContext : DbContext
    {
        if (boltOptions is null || !boltOptions.CanWrite)
        {
            return false;
        }

        var distinctIds = ids.Where(id => id != Guid.Empty).Distinct().ToList();

        if (distinctIds.Count == 0)
        {
            return false;
        }

        if (BoltExtensionsPropertyCache.GetOrAdd((dbContext.GetType(), name), static key => key.Item1.GetProperty(key.Item2))?.GetValue(dbContext) is not IQueryable<IEntity> linqQuery)
        {
            return false;
        }

        var changedIds = new List<Guid>();
        var dryRun = BoltDryRunScope.Current;

        if (dryRun is not null)
        {
            if (tombstones is not null && tombstones.TryGetValue(dryRun.RootId, out var rootTombstone))
            {
                dryRun.ObserveRoot(order, name, rootTombstone);
            }

            dryRun.ObserveRoot(order, name, distinctIds);
        }

        foreach (var chunk in distinctIds.Chunk(ExistingRowsQueryChunkSize))
        {
            var existEntityMap = await LoadExistingAsync(linqQuery, chunk, cancellationToken);

            foreach (var id in chunk)
            {
                if (existEntityMap.TryGetValue(id, out var existEntity))
                {
                    if (existEntity is IBaseEntity { Deleted: true })
                    {
                        continue;
                    }

                    if (dryRun is not null)
                    {
                        dryRun.Add(new BoltDryRunChange(order, name, id, BoltDryRunChangeKinds.Delete, []));
                    }
                    else if (existEntity is IBaseEntity existBaseEntity)
                    {
                        existBaseEntity.Deleted = true;

                        _ = dbContext.Update(existBaseEntity);
                    }
                    else
                    {
                        _ = dbContext.Remove(existEntity);
                    }

                    changedIds.Add(id);

                    continue;
                }

                if (tombstones is not null && tombstones.TryGetValue(id, out var tombstone) && tombstone is IBaseEntity tombstoneBaseEntity)
                {
                    if (dryRun is not null)
                    {
                        dryRun.Add(new BoltDryRunChange(order, name, id, BoltDryRunChangeKinds.Tombstone, []));
                    }
                    else
                    {
                        tombstoneBaseEntity.Deleted = true;

                        _ = dbContext.Add(tombstoneBaseEntity);
                    }

                    changedIds.Add(id);
                }
            }
        }

        if (changedIds.Count == 0)
        {
            return false;
        }

        if (dryRun is not null)
        {
            return true;
        }

        var boltTransaction = new BoltTransaction
        {
            TableName = name,
            Ids = string.Join(";", changedIds),
            Delete = true,
            SortOrder = order
        };

        _ = dbContext.Add(boltTransaction);

        return true;
    }

    private static async Task<Dictionary<Guid, IEntity>> LoadExistingAsync(IQueryable<IEntity> linqQuery, IReadOnlyList<Guid> ids, CancellationToken cancellationToken)
    {
        var existEntities = await linqQuery.IgnoreQueryFilters().AsNoTracking().Where(x => ids.Contains(x.Id)).ToListAsync(cancellationToken);

        return existEntities.ToDictionary(x => x.Id);
    }
}
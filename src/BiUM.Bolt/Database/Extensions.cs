using BiUM.Bolt.Database.Entities;
using BiUM.Contract.Models;
using BiUM.Core.Common.Configs;
using BiUM.Infrastructure.Common.Models;
using BiUM.Specialized.Database;
using Microsoft.EntityFrameworkCore;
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

        if (BoltExtensionsPropertyCache.GetOrAdd((dbContext.GetType(), name), static key => key.Item1.GetProperty(key.Item2))?.GetValue(dbContext) is not IQueryable<IEntity> linqQuery)
        {
            return false;
        }

        var existEntity = await linqQuery.IgnoreQueryFilters().AsNoTracking().Where(x => x.Id == entity.Id).ToListAsync(cancellationToken);

        if (existEntity.Count != 0 && BoltEntityComparer.AreEqual(dbContext, entity, existEntity[0]))
        {
            return false;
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

        var entityIds = entities.Select(e => e.Id).Distinct().ToList();

        var existEntities = await linqQuery.IgnoreQueryFilters().AsNoTracking().Where(x => entityIds.Contains(x.Id)).ToListAsync(cancellationToken);
        var existEntityMap = existEntities.ToDictionary(x => x.Id);

        var changedIds = new List<Guid>();

        foreach (var entity in entities.DistinctBy(e => e.Id))
        {
            if (!existEntityMap.TryGetValue(entity.Id, out var existEntity))
            {
                _ = dbContext.Add(entity);

                changedIds.Add(entity.Id);

                continue;
            }

            if (BoltEntityComparer.AreEqual(dbContext, entity, existEntity))
            {
                continue;
            }

            _ = dbContext.Update(entity);

            changedIds.Add(entity.Id);
        }

        if (changedIds.Count == 0)
        {
            return false;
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

    public static async Task<bool> Delete<TDbContext, TEntity>(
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

        if (BoltExtensionsPropertyCache.GetOrAdd((dbContext.GetType(), name), static key => key.Item1.GetProperty(key.Item2))?.GetValue(dbContext) is not IQueryable<IEntity> linqQuery)
        {
            return false;
        }

        var existEntity = await linqQuery.AsNoTracking().Where(x => x.Id == entity.Id).ToListAsync(cancellationToken);

        if (existEntity.Count != 0)
        {
            if (entity is IBaseEntity baseEntity)
            {
                baseEntity.Deleted = true;

                _ = dbContext.Update(baseEntity);
            }

            var boltTransaction = new BoltTransaction
            {
                TableName = name,
                Ids = entity.Id.ToString(),
                Delete = true,
                SortOrder = order
            };

            _ = dbContext.Add(boltTransaction);
        }

        return true;
    }

    public static async Task<bool> Delete<TDbContext>(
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
        if (boltOptions is null || !boltOptions.CanWrite)
        {
            return false;
        }

        if (id == Guid.Empty)
        {
            return false;
        }

        if (BoltExtensionsPropertyCache.GetOrAdd((dbContext.GetType(), name), static key => key.Item1.GetProperty(key.Item2))?.GetValue(dbContext) is not IQueryable<IEntity> linqQuery)
        {
            return false;
        }

        var existEntities = await linqQuery.AsNoTracking().Where(x => x.Id == id).ToListAsync(cancellationToken);

        if (existEntities.Count > 0)
        {
            var existEntity = existEntities.FirstOrDefault();

            if (existEntity is IBaseEntity baseEntity)
            {
                baseEntity.Deleted = true;

                _ = dbContext.Update(baseEntity);
            }

            var boltTransaction = new BoltTransaction
            {
                TableName = name,
                Ids = id.ToString(),
                Delete = true,
                SortOrder = order
            };

            _ = dbContext.Add(boltTransaction);
        }

        return true;
    }

    public static async Task<bool> Delete<TDbContext, TEntity>(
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

        var existEntities = await linqQuery.AsNoTracking().Where(x => entities.Select(e => e.Id).Contains(x.Id)).ToListAsync(cancellationToken);

        var deleteEntities = entities.Where(x => existEntities.Select(x => x.Id).Contains(x.Id));

        if (deleteEntities.Any())
        {
            foreach (var entity in deleteEntities)
            {
                if (entity is IBaseEntity baseEntity)
                {
                    baseEntity.Deleted = true;

                    _ = dbContext.Update(baseEntity);
                }
            }

            var boltTransaction = new BoltTransaction
            {
                TableName = name,
                Ids = string.Join(";", entities.Select(e => e.Id.ToString()).Distinct()),
                Delete = true,
                SortOrder = order
            };

            _ = dbContext.Add(boltTransaction);
        }

        return true;
    }

    public static async Task<bool> Delete<TDbContext>(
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
        if (boltOptions is null || !boltOptions.CanWrite)
        {
            return false;
        }

        if (ids is null || ids.Count == 0)
        {
            return false;
        }

        if (BoltExtensionsPropertyCache.GetOrAdd((dbContext.GetType(), name), static key => key.Item1.GetProperty(key.Item2))?.GetValue(dbContext) is not IQueryable<IEntity> linqQuery)
        {
            return false;
        }

        var existEntities = await linqQuery.AsNoTracking().Where(x => ids.Contains(x.Id)).ToListAsync(cancellationToken);

        if (existEntities.Count != 0)
        {
            foreach (var entity in existEntities)
            {
                if (entity is IBaseEntity baseEntity)
                {
                    baseEntity.Deleted = true;

                    _ = dbContext.Update(baseEntity);
                }
            }

            var boltTransaction = new BoltTransaction
            {
                TableName = name,
                Ids = string.Join(";", existEntities.Select(e => e.Id.ToString()).Distinct()),
                Delete = true,
                SortOrder = order
            };

            _ = dbContext.Add(boltTransaction);
        }

        return true;
    }
}
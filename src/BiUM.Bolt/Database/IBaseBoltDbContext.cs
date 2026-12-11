using BiUM.Bolt.Database.Entities;
using BiUM.Infrastructure.Common.Models;
using BiUM.Specialized.Database;
using Microsoft.EntityFrameworkCore;
using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace BiUM.Bolt.Database;

public interface IBaseBoltDbContext : IDbContext
{
    DbSet<BoltTransaction> BoltTransactions { get; }

    Task<bool> AddOrUpdate<TEntity>(int order, string name, TEntity entity, CancellationToken cancellationToken) where TEntity : IEntity;
    Task<bool> AddOrUpdate<TEntity>(int order, string name, IList<TEntity> entities, CancellationToken cancellationToken) where TEntity : IEntity;
    Task<bool> Delete<TEntity>(int order, string name, TEntity entity, CancellationToken cancellationToken) where TEntity : IEntity;
    Task<bool> Delete(int order, string name, Guid id, CancellationToken cancellationToken);
    Task<bool> Delete<TEntity>(int order, string name, IList<TEntity> entities, CancellationToken cancellationToken) where TEntity : IEntity;
    Task<bool> Delete(int order, string name, IList<Guid> ids, CancellationToken cancellationToken);

    Task<bool> DeleteOrTombstone<TEntity>(int order, string name, IList<TEntity> entities, CancellationToken cancellationToken) where TEntity : IEntity
        => Delete(order, name, entities, cancellationToken);

    async Task FlushAsync(CancellationToken cancellationToken)
    {
        await SaveChangesAsync(cancellationToken);

        if (this is DbContext dbContext)
        {
            dbContext.ChangeTracker.Clear();
        }
    }
}

public interface IBaseBoltDomainDbContext : IDbContext
{
    DbSet<BoltStatus> BoltStatuses { get; }
}
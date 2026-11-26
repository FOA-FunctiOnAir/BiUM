using BiUM.Bolt.Database.Entities;
using BiUM.Core.Audit;
using BiUM.Core.Common.Configs;
using BiUM.Core.Common.Utils;
using BiUM.Core.Database;
using BiUM.Infrastructure.Common.Models;
using BiUM.Specialized.Database;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;

namespace BiUM.Bolt.Database;

public abstract class BoltDbContextInitialiser<TBoltDbContext, TDbContext> : DbContextInitialiser<TDbContext>, IBoltDbContextInitialiser
    where TBoltDbContext : DbContext
    where TDbContext : DbContext
{
    private static readonly ConcurrentDictionary<Type, Func<DbContext, IQueryable>> IgnoringFiltersQueryFactoryCache = new();

    protected TBoltDbContext BoltDbContext { get; }
    protected BoltOptions BoltOptions { get; }

    protected BoltDbContextInitialiser(IServiceProvider serviceProvider, IOptions<BoltOptions> boltOptions, TBoltDbContext boltDbContext, TDbContext dbContext)
        : base(dbContext, serviceProvider)
    {
        BoltOptions = boltOptions.Value;
        BoltDbContext = boltDbContext;
    }

    public override async Task InitialiseAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            var configuration = ServiceProvider.GetRequiredService<IConfiguration>();

            await EfDatabaseInitialiser.InitialiseSchemaAsync(BoltDbContext, configuration, bolt: true, cancellationToken);
        }
        catch (Exception ex)
        {
            Logger.LogError(ex, "An error occurred while initialising the bolt database.");

            throw;
        }
    }

    public virtual async Task EqualizeAsync(CancellationToken cancellationToken = default)
    {
        if (!BoltOptions.CanRead)
        {
            return;
        }

        using var auditSuppression = AuditSuppressionScope.Begin();

        BoltStatus? boltStatus = null;
        BoltTransaction? lastTransaction = null;

        var boltStatuses = await GetResultsFromTable<TDbContext, BoltStatus>(
            DbContext,
            $"SELECT * FROM dbo.\"__BOLT_STATUS\" WHERE \"ACTIVE\" = true ORDER BY \"CREATED\" DESC, \"CREATED_TIME\" DESC",
            cancellationToken);

        if (boltStatuses.Any())
        {
            boltStatus = boltStatuses[0];
        }

        if (boltStatuses.Count > 1)
        {
            foreach (var staleStatus in boltStatuses.Skip(1))
            {
                staleStatus.Active = false;

                _ = DbContext.Update(staleStatus);
            }

            await SaveChangesTransactionallyAsync(cancellationToken);

            DbContext.ChangeTracker.Clear();
        }

        if (boltStatus?.LastTransactionId is not null)
        {
            var boltTransactions = await GetResultsFromTable<TBoltDbContext, BoltTransaction>(
                BoltDbContext,
                FormattableStringFactory.Create($"SELECT * FROM dbo.\"__BOLT_TRANSACTION\" WHERE \"ID\" = '{boltStatus.LastTransactionId}'"),
                cancellationToken);

            if (boltTransactions.Any())
            {
                lastTransaction = boltTransactions[0];
            }
        }

        var lastTransactionQueryStatement = lastTransaction is null ? string.Empty : $" WHERE \"ID\" != '{lastTransaction.Id}' AND (\"CREATED\" > '{lastTransaction.Created:yyyy-MM-dd}' or (\"CREATED\" = '{lastTransaction.Created:yyyy-MM-dd}' and \"CREATED_TIME\" > '{lastTransaction.CreatedTime:HH:mm:ss}'))";
        var lastTransactionQuery = "SELECT * FROM dbo.\"__BOLT_TRANSACTION\"" + (string.IsNullOrEmpty(lastTransactionQueryStatement) ? "" : lastTransactionQueryStatement) + " ORDER BY \"CREATED\" ASC, \"SORT_ORDER\" ASC, \"CREATED_TIME\" ASC";

        var allTransactions = await GetResultsFromTable<TBoltDbContext, BoltTransaction>(
            BoltDbContext,
            FormattableStringFactory.Create(lastTransactionQuery),
            cancellationToken);

        if (!allTransactions.Any())
        {
            return;
        }

        var isError = false;
        var transactionId = Guid.Empty;
        Guid? lastTransactionId = null;
        Guid? lastCorrelationId = null;
        List<Guid> executedCorrelations = [];

        try
        {
            foreach (var mainTransaction in allTransactions)
            {
                if (executedCorrelations.Contains(mainTransaction.CorrelationId))
                {
                    continue;
                }

                lastCorrelationId = mainTransaction.CorrelationId;

                var groupTransactions = allTransactions
                    .Where(t => t.CorrelationId == mainTransaction.CorrelationId)
                    .OrderBy(t => t.Created.ToDateTime(t.CreatedTime))
                    .ThenBy(t => t.SortOrder)
                    .ToList();

                var trackedEntities = new Dictionary<(Type, Guid), IEntity>();
                var stagedCount = 0;

                foreach (var transaction in groupTransactions)
                {
                    transactionId = transaction.Id;

                    var ids = transaction.Ids?.Trim().Split(";");
                    var guidIds = ids?.Select(x => new Guid(x.Trim()));
                    var allIds = guidIds ?? [];

                    var uniqueIds = allIds.Distinct().ToArray();

                    if (uniqueIds.Length == 0)
                    {
                        continue;
                    }

                    var boltContextDbSetProp = Extensions.BoltExtensionsPropertyCache.GetOrAdd((BoltDbContext.GetType(), transaction.TableName), static key => key.Item1.GetProperty(key.Item2));
                    var contextDbSetProp = Extensions.BoltExtensionsPropertyCache.GetOrAdd((DbContext.GetType(), transaction.TableName), static key => key.Item1.GetProperty(key.Item2));

                    if (boltContextDbSetProp is null || contextDbSetProp is null)
                    {
                        continue;
                    }

                    var boltEntityClrType = boltContextDbSetProp.PropertyType.GetGenericArguments()[0];
                    var targetEntityClrType = contextDbSetProp.PropertyType.GetGenericArguments()[0];

                    var entityType = BoltDbContext.Model.FindEntityType(boltEntityClrType);
                    var hasParentId = entityType?.FindProperty("ParentId") is not null;

                    IEnumerable<Guid[]> idChunks = hasParentId ? [uniqueIds] : uniqueIds.Chunk(Extensions.ExistingRowsQueryChunkSize);

                    foreach (var idChunk in idChunks)
                    {
                        var targetEntities = await LoadByIdsAsync(GetQueryableIgnoringFilters(DbContext, targetEntityClrType).Cast<IEntity>(), idChunk, cancellationToken);

                        if (transaction.Delete)
                        {
                            foreach (var targetEntity in targetEntities)
                            {
                                if (targetEntity is IBaseEntity { Deleted: true })
                                {
                                    continue;
                                }

                                ReplaceTracked(trackedEntities, targetEntityClrType, targetEntity);

                                DbContext.Remove(targetEntity);

                                stagedCount++;
                            }
                        }
                        else
                        {
                            var boltEntities = await LoadByIdsAsync(GetQueryableIgnoringFilters(BoltDbContext, boltEntityClrType).Cast<IEntity>(), idChunk, cancellationToken);

                            if (hasParentId)
                            {
                                boltEntities = OrderHierarchically(boltEntities, boltEntityClrType);
                            }

                            var targetEntityMap = targetEntities.ToDictionary(t => t.Id);

                            foreach (var boltEntity in boltEntities)
                            {
                                if (!targetEntityMap.TryGetValue(boltEntity.Id, out var targetEntity))
                                {
                                    ReplaceTracked(trackedEntities, boltEntityClrType, boltEntity);

                                    DbContext.Add(boltEntity);

                                    stagedCount++;

                                    continue;
                                }

                                if (BoltEntityComparer.AreEqual(DbContext, boltEntity, targetEntity))
                                {
                                    continue;
                                }

                                ReplaceTracked(trackedEntities, boltEntityClrType, boltEntity);

                                DbContext.Update(boltEntity);

                                stagedCount++;
                            }
                        }

                        if (!hasParentId && stagedCount >= Extensions.ExistingRowsQueryChunkSize)
                        {
                            await SaveChangesTransactionallyAsync(cancellationToken);

                            DbContext.ChangeTracker.Clear();
                            trackedEntities.Clear();
                            stagedCount = 0;
                        }
                    }
                }

                await SaveChangesTransactionallyAsync(cancellationToken);

                lastTransactionId = transactionId;

                DbContext.ChangeTracker.Clear();

                executedCorrelations.Add(mainTransaction.CorrelationId);
            }
        }
        catch (Exception ex)
        {
            isError = true;

            DbContext.ChangeTracker.Clear();

            if (boltStatus is not null)
            {
                boltStatus.Active = false;

                _ = DbContext.Update(boltStatus);
            }

            var newBoltStatus = new BoltStatus
            {
                Id = GuidGenerator.New(),
                Active = true,
                LastTransactionId = lastTransactionId ?? boltStatus?.LastTransactionId,
                Error = $"CorrelationId: {lastCorrelationId}, TransactionId: {transactionId}\nMessage: {ex}"
            };

            _ = DbContext.Add(newBoltStatus);

            await SaveChangesTransactionallyAsync(cancellationToken);
        }
        finally
        {
            if (!isError)
            {
                var last = allTransactions
                    .OrderByDescending(x => x.Created)
                    .ThenByDescending(x => x.CreatedTime)
                    .ThenByDescending(x => x.SortOrder)
                    .First();

                if (boltStatus is not null)
                {
                    boltStatus.Active = false;

                    _ = DbContext.Update(boltStatus);
                }

                var newBoltStatus = new BoltStatus
                {
                    Id = GuidGenerator.New(),
                    Active = true,
                    LastTransactionId = last.Id,
                    Error = null
                };

                _ = DbContext.Add(newBoltStatus);

                await SaveChangesTransactionallyAsync(cancellationToken);
            }
        }
    }

    private void ReplaceTracked(Dictionary<(Type, Guid), IEntity> trackedEntities, Type clrType, IEntity entity)
    {
        var key = (clrType, entity.Id);

        if (trackedEntities.TryGetValue(key, out var previous))
        {
            DbContext.Entry(previous).State = EntityState.Detached;
        }

        trackedEntities[key] = entity;
    }

    private async Task SaveChangesTransactionallyAsync(CancellationToken cancellationToken)
    {
        var runner = ServiceProvider.GetService<ITransactionalUnitOfWorkRunner>();

        if (runner is not null)
        {
            await runner.RunAsync(() => DbContext.SaveChangesAsync(cancellationToken), cancellationToken);
        }
        else
        {
            _ = await DbContext.SaveChangesAsync(cancellationToken);
        }
    }

    private static async Task<List<IEntity>> LoadByIdsAsync(IQueryable<IEntity> query, Guid[] ids, CancellationToken cancellationToken)
    {
        var result = new List<IEntity>(ids.Length);

        foreach (var chunk in ids.Chunk(Extensions.ExistingRowsQueryChunkSize))
        {
            result.AddRange(await query.Where(x => chunk.Contains(x.Id)).ToListAsync(cancellationToken));
        }

        return result;
    }

    private static IQueryable GetQueryableIgnoringFilters(DbContext context, Type entityClrType)
    {
        var factory = IgnoringFiltersQueryFactoryCache.GetOrAdd(entityClrType, type =>
        {
            var setMethod = typeof(DbContext)
                .GetMethods()
                .Single(m =>
                    m is { Name: nameof(Microsoft.EntityFrameworkCore.DbContext.Set), IsGenericMethod: true } &&
                    m.GetParameters().Length == 0)
                .MakeGenericMethod(type);

            var ignoreMethod = typeof(EntityFrameworkQueryableExtensions)
                .GetMethods()
                .Single(m =>
                    m is { Name: nameof(EntityFrameworkQueryableExtensions.IgnoreQueryFilters), IsGenericMethod: true } &&
                    m.GetParameters().Length == 1)
                .MakeGenericMethod(type);

            var noTrackingMethod = typeof(EntityFrameworkQueryableExtensions)
                .GetMethods()
                .Single(m =>
                    m is { Name: nameof(EntityFrameworkQueryableExtensions.AsNoTracking), IsGenericMethod: true } &&
                    m.GetParameters().Length == 1)
                .MakeGenericMethod(type);

            return ctx =>
            {
                var q = setMethod.Invoke(ctx, null)!;
                q = ignoreMethod.Invoke(null, [q])!;
                q = noTrackingMethod.Invoke(null, [q])!;

                return (IQueryable)q;
            };
        });

        return factory.Invoke(context);
    }

    private static async Task<IList<TResultEntity>> GetResultsFromTable<TTargetDbContext, TResultEntity>(TTargetDbContext context, FormattableString queryString, CancellationToken cancellationToken)
        where TTargetDbContext : DbContext
    {
        var query = context.Database.SqlQuery<TResultEntity>(queryString);

        return await query.ToArrayAsync(cancellationToken);
    }

    private static List<IEntity> OrderHierarchically(List<IEntity> entities, Type entityClrType)
    {
        var parentProp = Extensions.BoltExtensionsPropertyCache.GetOrAdd((entityClrType, "ParentId"), static key => key.Item1.GetProperty(key.Item2));

        if (parentProp is null)
        {
            return entities;
        }

        var lookup = entities.ToLookup(e =>
        {
            var pid = parentProp.GetValue(e);

            return pid is null ? Guid.Empty : (Guid)pid;
        });

        var result = new List<IEntity>();

        foreach (var root in lookup[Guid.Empty])
        {
            Visit(root);
        }

        return result;

        void Visit(IEntity entity)
        {
            result.Add(entity);

            var id = entity.Id;

            foreach (var child in lookup[id])
            {
                Visit(child);
            }
        }
    }
}
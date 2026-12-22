using BiUM.Bolt.Database.Entities;
using BiUM.Bolt.Services;
using BiUM.Core.Audit;
using BiUM.Core.Common.Configs;
using BiUM.Core.Common.Utils;
using BiUM.Core.Database;
using BiUM.Core.MessageBroker;
using BiUM.Core.MessageBroker.EntityEvents;
using BiUM.Specialized.Database;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Npgsql;
using System;
using System.Collections.Generic;
using System.Data;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace BiUM.Bolt.Database;

public abstract class BoltDbContextInitialiser<TBoltDbContext, TDbContext> : DbContextInitialiser<TDbContext>, IBoltDbContextInitialiser
    where TBoltDbContext : DbContext
    where TDbContext : DbContext
{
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

            await EfDatabaseInitialiser.InitialiseSchemaAsync(BoltDbContext, configuration, BoltMigrations.AssemblySuffix, cancellationToken);
        }
        catch (Exception ex)
        {
            Logger.LogError(ex, "An error occurred while initialising the bolt database.");

            throw;
        }
    }

    public virtual async Task<BoltPendingInfo> GetPendingAsync(CancellationToken cancellationToken = default)
    {
        if (!BoltOptions.CanRead)
        {
            return new BoltPendingInfo();
        }

        var boltStatus = await DbContext.Set<BoltStatus>()
            .IgnoreQueryFilters()
            .AsNoTracking()
            .Where(x => x.Active)
            .OrderByDescending(x => x.Created)
            .ThenByDescending(x => x.CreatedTime)
            .FirstOrDefaultAsync(cancellationToken);

        var transactions = BoltDbContext.Set<BoltTransaction>().IgnoreQueryFilters().AsNoTracking();
        var lastTransaction = boltStatus?.LastTransactionId is Guid lastTransactionId
            ? await transactions.FirstOrDefaultAsync(x => x.Id == lastTransactionId, cancellationToken)
            : null;

        var pending = BoltTransactionQueries.Pending(transactions, lastTransaction);
        var pendingTransactions = await pending.CountAsync(cancellationToken);
        var pendingGroups = pendingTransactions == 0 ? 0 : await pending.Select(x => x.CorrelationId).Distinct().CountAsync(cancellationToken);

        return new BoltPendingInfo
        {
            PendingGroups = pendingGroups,
            PendingTransactions = pendingTransactions,
            LastAppliedTransactionAt = lastTransaction is null ? null : lastTransaction.Created.ToDateTime(lastTransaction.CreatedTime),
            LastError = boltStatus?.Error
        };
    }

    public virtual async Task<BoltEqualizeResult> EqualizeAsync(CancellationToken cancellationToken = default)
    {
        if (!BoltOptions.CanRead)
        {
            return new BoltEqualizeResult();
        }

        using var auditSuppression = AuditSuppressionScope.Begin();
        using var entityEventSuppression = EntityEventSuppressionScope.Begin();
        using var entityChangesSuppression = EntityChangesSuppressionScope.Begin();

        var boltStatus = await GetActiveStatusAsync(cancellationToken);
        var outcome = new BoltApplyOutcome();

        try
        {
            var strategy = DbContext.Database.CreateExecutionStrategy();

            outcome = await strategy.ExecuteAsync(() => ApplyPendingAsync(boltStatus, cancellationToken));
        }
        catch (Exception ex)
        {
            DbContext.ChangeTracker.Clear();

            if (boltStatus is not null)
            {
                boltStatus.Active = false;

                _ = DbContext.Update(boltStatus);
            }

            _ = DbContext.Add(new BoltStatus
            {
                Id = GuidGenerator.New(),
                Active = true,
                LastTransactionId = boltStatus?.LastTransactionId,
                Error = $"Message: {ex}"
            });

            await SaveChangesTransactionallyAsync(CancellationToken.None);

            DbContext.ChangeTracker.Clear();

            return new BoltEqualizeResult
            {
                PendingGroups = outcome.PendingGroups,
                Error = ex.Message
            };
        }

        if (outcome.PendingTransactions == 0)
        {
            return new BoltEqualizeResult();
        }

        Logger.LogInformation(
            "Bolt applied {Transactions} transactions ({Groups} groups) over {Tables} tables, {Rows} rows changed.",
            outcome.PendingTransactions,
            outcome.PendingGroups,
            outcome.Tables,
            outcome.AppliedRows);

        long clearedKeys = 0;

        if (outcome.AppliedRows > 0 && ServiceProvider.GetService<BoltCacheCleaner>() is { } cacheCleaner)
        {
            clearedKeys = await cacheCleaner.ClearAsync();
        }

        return new BoltEqualizeResult
        {
            PendingGroups = outcome.PendingGroups,
            AppliedGroups = outcome.PendingGroups,
            AppliedRows = outcome.AppliedRows,
            ClearedKeys = clearedKeys
        };
    }

    private async Task<BoltApplyOutcome> ApplyPendingAsync(BoltStatus? boltStatus, CancellationToken cancellationToken)
    {
        DbContext.ChangeTracker.Clear();

        var boltDatabase = BoltDbContext.Database;
        var localDatabase = DbContext.Database;
        var isPostgres = boltDatabase.ProviderName?.Contains("Npgsql", StringComparison.Ordinal) is true;
        var isSqlServer = boltDatabase.ProviderName?.Contains("SqlServer", StringComparison.Ordinal) is true;

        if (!isPostgres && !isSqlServer)
        {
            throw new NotSupportedException($"Bolt apply supports PostgreSQL and MSSQL only (provider: {boltDatabase.ProviderName}).");
        }

        var stages = new List<string>();
        IBoltBulkApplier? applier = null;
        var localOpened = false;

        await boltDatabase.OpenConnectionAsync(cancellationToken);

        try
        {
            await using var boltTransaction = await boltDatabase.BeginTransactionAsync(isPostgres ? IsolationLevel.RepeatableRead : IsolationLevel.ReadCommitted, cancellationToken);

            var transactions = BoltDbContext.Set<BoltTransaction>().IgnoreQueryFilters().AsNoTracking();
            var lastTransaction = boltStatus?.LastTransactionId is Guid lastTransactionId
                ? await transactions.FirstOrDefaultAsync(x => x.Id == lastTransactionId, cancellationToken)
                : null;

            var pending = await BoltTransactionQueries.Pending(transactions, lastTransaction).ToListAsync(cancellationToken);

            if (pending.Count == 0)
            {
                return new BoltApplyOutcome();
            }

            var tables = BoltApplyPlan.Build(DbContext, pending, isPostgres ? "public" : "dbo");

            await localDatabase.OpenConnectionAsync(cancellationToken);

            localOpened = true;

            var boltColumns = await BoltSchemaCheck.ReadColumnsAsync(boltDatabase.GetDbConnection(), boltTransaction.GetDbTransaction(), tables, cancellationToken);
            var localColumns = await BoltSchemaCheck.ReadColumnsAsync(localDatabase.GetDbConnection(), null, tables, cancellationToken);
            var differences = BoltSchemaCheck.Compare(tables, boltColumns, localColumns);

            if (differences.Count > 0)
            {
                throw new BoltSchemaMismatchException(differences);
            }

            await using var localTransaction = await localDatabase.BeginTransactionAsync(cancellationToken);

            applier = isPostgres
                ? new NpgsqlBoltBulkApplier((NpgsqlConnection)localDatabase.GetDbConnection(), (NpgsqlConnection)boltDatabase.GetDbConnection())
                : new SqlServerBoltBulkApplier(
                    (SqlConnection)localDatabase.GetDbConnection(),
                    () => localDatabase.CurrentTransaction?.GetDbTransaction() as SqlTransaction,
                    (SqlConnection)boltDatabase.GetDbConnection(),
                    () => boltDatabase.CurrentTransaction?.GetDbTransaction() as SqlTransaction);

            var stageMap = await BoltBulkApply.StageAsync(applier, tables, BoltBulkApply.NewRunKey(), stages, cancellationToken);

            await boltTransaction.CommitAsync(cancellationToken);

            var appliedRows = await BoltBulkApply.MergeAsync(applier, tables, stageMap, cancellationToken);

            if (boltStatus is not null)
            {
                boltStatus.Active = false;

                _ = DbContext.Update(boltStatus);
            }

            _ = DbContext.Add(new BoltStatus
            {
                Id = GuidGenerator.New(),
                Active = true,
                LastTransactionId = pending[^1].Id,
                Error = null
            });

            _ = await DbContext.SaveChangesAsync(cancellationToken);

            await localTransaction.CommitAsync(CancellationToken.None);

            return new BoltApplyOutcome
            {
                PendingTransactions = pending.Count,
                PendingGroups = pending.Select(x => x.CorrelationId).Distinct().Count(),
                Tables = tables.Count,
                AppliedRows = appliedRows
            };
        }
        finally
        {
            DbContext.ChangeTracker.Clear();

            if (applier is not null && stages.Count > 0)
            {
                await BoltBulkApply.DropStagesAsync(applier, stages, Logger);
            }

            if (localOpened)
            {
                await localDatabase.CloseConnectionAsync();
            }

            await boltDatabase.CloseConnectionAsync();
        }
    }

    private async Task<BoltStatus?> GetActiveStatusAsync(CancellationToken cancellationToken)
    {
        var boltStatuses = await DbContext.Set<BoltStatus>()
            .IgnoreQueryFilters()
            .AsNoTracking()
            .Where(x => x.Active)
            .OrderByDescending(x => x.Created)
            .ThenByDescending(x => x.CreatedTime)
            .ToListAsync(cancellationToken);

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

        return boltStatuses.FirstOrDefault();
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

    private sealed class BoltApplyOutcome
    {
        public int PendingTransactions { get; init; }

        public int PendingGroups { get; init; }

        public int Tables { get; init; }

        public int AppliedRows { get; init; }
    }
}
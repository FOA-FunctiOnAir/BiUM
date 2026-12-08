using BiUM.Bolt.Database;
using BiUM.Contract.Models;
using BiUM.Core.Authorization;
using BiUM.Infrastructure.Common.Models;
using BiUM.Infrastructure.Common.Services;
using BiUM.Specialized.Compensation;
using BiUM.Specialized.Interceptors;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using System;
using System.Threading;
using System.Threading.Tasks;

namespace BiUM.Bolt.Interceptors;

public class BoltEntitySaveChangesInterceptor : SaveChangesInterceptor
{
    private readonly ICorrelationContextProvider _correlationContextProvider;
    private readonly IDateTimeService _dateTimeService;
    private readonly IServiceProvider _serviceProvider;

    public BoltEntitySaveChangesInterceptor(ICorrelationContextProvider correlationContextProvider, IDateTimeService dateTimeService, IServiceProvider serviceProvider)
    {
        _correlationContextProvider = correlationContextProvider;
        _dateTimeService = dateTimeService;
        _serviceProvider = serviceProvider;
    }

    public override InterceptionResult<int> SavingChanges(DbContextEventData eventData, InterceptionResult<int> result)
    {
        EnsureNotDryRun(eventData.Context);
        UpdateEntities(eventData.Context);
        CompensationEntityProcessor.Apply(eventData.Context!, _correlationContextProvider, _serviceProvider, _dateTimeService);

        return base.SavingChanges(eventData, result);
    }

    public override async ValueTask<InterceptionResult<int>> SavingChangesAsync(DbContextEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
    {
        EnsureNotDryRun(eventData.Context);
        UpdateEntities(eventData.Context);
        await CompensationEntityProcessor.ApplyAsync(eventData.Context!, _correlationContextProvider, _serviceProvider, _dateTimeService, cancellationToken);

        return await base.SavingChangesAsync(eventData, result, cancellationToken);
    }

    public override int SavedChanges(SaveChangesCompletedEventData eventData, int result)
    {
        return base.SavedChanges(eventData, result);
    }

    public override ValueTask<int> SavedChangesAsync(SaveChangesCompletedEventData eventData, int result, CancellationToken cancellationToken = default)
    {
        return base.SavedChangesAsync(eventData, result, cancellationToken);
    }

    private static void EnsureNotDryRun(DbContext? dbContext)
    {
        if (BoltDryRunScope.IsActive && dbContext?.ChangeTracker.HasChanges() is true)
        {
            throw new InvalidOperationException("Bolt changes cannot be saved during a Bolt compare (dry run).");
        }
    }

    private void UpdateEntities(DbContext? dbContext)
    {
        if (dbContext is null)
        {
            return;
        }

        var correlationContext = _correlationContextProvider.Get() ?? CorrelationContext.Empty;

        foreach (var entry in dbContext.ChangeTracker.Entries<BaseEntity>())
        {
            if (entry.State == EntityState.Added)
            {
                EntityAuditStamper.StampAdded(entry.Entity, correlationContext, _dateTimeService);
            }
            else if (entry.State == EntityState.Modified || entry.HasChangedOwnedEntities())
            {
                EntityAuditStamper.StampModified(entry.Entity, correlationContext, _dateTimeService);
            }
        }
    }
}
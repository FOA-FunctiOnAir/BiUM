using BiUM.Core.Authorization;
using BiUM.Core.Licensing;
using BiUM.Core.MessageBroker.EntityEvents;
using BiUM.Infrastructure.Common.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace BiUM.Specialized.Services.Licensing;

public sealed partial class LicenseCapacityEnforcer
{
    private readonly IReadOnlyList<LicenseCapacityRegistration> _registrations;
    private readonly IReadOnlyList<LicenseCapacitySumRegistration> _sumRegistrations;
    private readonly LicenseEntitlementStore _store;
    private readonly LicenseCapacityLockScope _lockScope;
    private readonly ICorrelationContextAccessor _correlationContextAccessor;
    private readonly IDateTimeService _dateTimeService;
    private readonly LicenseExceededReporter _exceededReporter;
    private readonly ILogger<LicenseCapacityEnforcer> _logger;

    public LicenseCapacityEnforcer(
        IEnumerable<LicenseCapacityRegistration> registrations,
        LicenseEntitlementStore store,
        LicenseCapacityLockScope lockScope,
        ICorrelationContextAccessor correlationContextAccessor,
        IDateTimeService dateTimeService,
        LicenseExceededReporter exceededReporter,
        ILogger<LicenseCapacityEnforcer> logger,
        IEnumerable<LicenseCapacitySumRegistration>? sumRegistrations = null)
    {
        _registrations = registrations.ToList();
        _sumRegistrations = sumRegistrations?.ToList() ?? [];
        _store = store;
        _lockScope = lockScope;
        _correlationContextAccessor = correlationContextAccessor;
        _dateTimeService = dateTimeService;
        _exceededReporter = exceededReporter;
        _logger = logger;
    }

    public bool HasRegistrations => _registrations.Count > 0 || _sumRegistrations.Count > 0;

    public async Task EnforceAsync(DbContext dbContext, CancellationToken cancellationToken)
    {
        if (!HasRegistrations || LicenseCheckSuppressionScope.IsSuppressed || EntityEventSuppressionScope.IsSuppressed)
        {
            return;
        }

        var context = _correlationContextAccessor.CorrelationContext;
        var fallbackHolderId = context?.TenantId;

        await EnforceSumAsync(dbContext, fallbackHolderId, context?.ApplicationId, cancellationToken);

        foreach (var featureGroup in _registrations.GroupBy(r => r.FeatureCode, StringComparer.OrdinalIgnoreCase))
        {
            var registrations = featureGroup
                .Where(r => dbContext.Model.FindEntityType(r.EntityType) is not null)
                .ToList();

            if (registrations.Count == 0)
            {
                continue;
            }

            var changes = registrations.SelectMany(r => r.CollectChanges(dbContext, fallbackHolderId)).ToList();

            var holderIds = changes
                .Where(c => c.CurrentHolderId is not null)
                .Select(c => c.CurrentHolderId!.Value)
                .Distinct()
                .ToList();

            foreach (var holderId in holderIds)
            {
                if (LicenseService.IsExemptHolder(holderId))
                {
                    continue;
                }

                await EnforceHolderAsync(dbContext, featureGroup.Key, registrations, changes, holderId, context?.ApplicationId, cancellationToken);
            }
        }
    }

    private async Task EnforceHolderAsync(
        DbContext dbContext,
        string featureCode,
        IReadOnlyList<LicenseCapacityRegistration> registrations,
        IReadOnlyList<LicenseCapacityChange> changes,
        Guid holderId,
        Guid? applicationId,
        CancellationToken cancellationToken)
    {
        var arriving = changes.Where(c => c.CurrentHolderId == holderId).ToList();
        var leaving = changes.Count(c => c.OriginalHolderId == holderId);

        var entitlements = await _store.GetEntitlementsAsync(holderId);

        if (entitlements is null)
        {
            _logger.LogWarning("Licence entitlements unavailable for holder {HolderId}; capacity {FeatureCode} is not enforced", holderId, featureCode);

            return;
        }

        var statusResult = LicenseLimitEvaluator.EvaluateStatus(featureCode, entitlements.GetEffectiveStatus(_dateTimeService.Now), true);

        if (!statusResult.Allowed)
        {
            await _exceededReporter.ReportAsync(holderId, applicationId, statusResult, arriving.Count, entitlements.Enforced, cancellationToken);

            if (entitlements.Enforced)
            {
                throw new LicenseException(statusResult);
            }

            return;
        }

        var limit = entitlements.FindLimit(featureCode, applicationId);

        if (arriving.Count == 0 || limit is { } knownLimit && HolderEntitlementsExtensions.IsUnlimited(knownLimit))
        {
            return;
        }

        await _lockScope.EnsureAsync(LicenseCapacityLockScope.GetLockName(holderId, featureCode), cancellationToken);

        long dbUsed = 0;

        foreach (var registration in registrations)
        {
            dbUsed += await registration.CountAsync(dbContext, holderId, cancellationToken);
        }

        var used = Math.Max(0, dbUsed - leaving);

        var result = LicenseLimitEvaluator.Evaluate(featureCode, limit, used, arriving.Count);

        if (result.Allowed)
        {
            return;
        }

        await _exceededReporter.ReportAsync(holderId, applicationId, result, arriving.Count, entitlements.Enforced, cancellationToken);

        if (!entitlements.Enforced)
        {
            return;
        }

        var available = limit is { } value ? Math.Max(0, value - used) : 0;

        var rejected = arriving
            .Skip((int)Math.Min(available, arriving.Count))
            .ToList();

        if (rejected.Any(c => c.Registration.OnExceeded == CapacityExceededBehavior.Reject))
        {
            throw new LicenseException(result);
        }

        foreach (var change in rejected)
        {
            change.Registration.MarkPending(change.Entity);
        }

        _logger.LogInformation(
            "{Count} {FeatureCode} record(s) of holder {HolderId} saved as licence pending (limit {Limit}, used {Used})",
            rejected.Count,
            featureCode,
            holderId,
            limit ?? 0,
            used);
    }
}
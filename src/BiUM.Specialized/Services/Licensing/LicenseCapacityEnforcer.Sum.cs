using BiUM.Core.Licensing;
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
    private async Task EnforceSumAsync(DbContext dbContext, Guid? fallbackHolderId, Guid? applicationId, CancellationToken cancellationToken)
    {
        if (_sumRegistrations.Count == 0)
        {
            return;
        }

        foreach (var featureGroup in _sumRegistrations.GroupBy(r => r.FeatureCode, StringComparer.OrdinalIgnoreCase))
        {
            var registrations = featureGroup
                .Where(r => dbContext.Model.FindEntityType(r.EntityType) is not null)
                .ToList();

            if (registrations.Count == 0)
            {
                continue;
            }

            var changes = new List<LicenseCapacitySumChange>();

            foreach (var registration in registrations)
            {
                changes.AddRange(await registration.CollectChangesAsync(dbContext, fallbackHolderId, cancellationToken));
            }

            foreach (var unresolved in changes.Where(c => c.CurrentValue > 0 && c.CurrentHolderId is null))
            {
                _logger.LogWarning(
                    "Licence holder of a {EntityType} record could not be resolved; capacity {FeatureCode} is not enforced for it",
                    unresolved.Entity.GetType().Name,
                    featureGroup.Key);
            }

            var holderIds = changes
                .Where(c => c.CurrentHolderId is { } holderId && c.GetIncrease(holderId) > 0)
                .Select(c => c.CurrentHolderId!.Value)
                .Distinct()
                .ToList();

            foreach (var holderId in holderIds)
            {
                if (LicenseService.IsExemptHolder(holderId))
                {
                    continue;
                }

                await EnforceSumHolderAsync(dbContext, featureGroup.Key, registrations, changes, holderId, applicationId, cancellationToken);
            }
        }
    }

    private async Task EnforceSumHolderAsync(
        DbContext dbContext,
        string featureCode,
        IReadOnlyList<LicenseCapacitySumRegistration> registrations,
        IReadOnlyList<LicenseCapacitySumChange> changes,
        Guid holderId,
        Guid? applicationId,
        CancellationToken cancellationToken)
    {
        var increasing = changes.Where(c => c.GetIncrease(holderId) > 0).ToList();
        var arriving = increasing.Sum(c => c.GetContribution(holderId, false));
        var netIncrease = changes.Sum(c => c.GetIncrease(holderId));

        var entitlements = await _store.GetEntitlementsAsync(holderId);

        if (entitlements is null)
        {
            _logger.LogWarning("Licence entitlements unavailable for holder {HolderId}; capacity {FeatureCode} is not enforced", holderId, featureCode);

            return;
        }

        var statusResult = LicenseLimitEvaluator.EvaluateStatus(featureCode, entitlements.GetEffectiveStatus(_dateTimeService.Now), true);

        if (!statusResult.Allowed)
        {
            await _exceededReporter.ReportAsync(holderId, applicationId, statusResult, LicenseLimitEvaluator.ToReportedAmount(arriving), entitlements.Enforced, cancellationToken);

            if (entitlements.Enforced)
            {
                throw new LicenseException(statusResult);
            }

            return;
        }

        var limit = entitlements.FindLimit(featureCode, applicationId);

        if (netIncrease <= 0 || limit is { } knownLimit && HolderEntitlementsExtensions.IsUnlimited(knownLimit))
        {
            return;
        }

        await _lockScope.EnsureAsync(LicenseCapacityLockScope.GetLockName(holderId, featureCode), cancellationToken);

        decimal dbTotal = 0;

        foreach (var registration in registrations)
        {
            dbTotal += await registration.SumAsync(dbContext, holderId, cancellationToken);
        }

        var leaving = changes.Sum(c => c.GetContribution(holderId, true));
        var steady = changes.Where(c => c.GetIncrease(holderId) <= 0).Sum(c => c.GetContribution(holderId, false));
        var used = Math.Max(0, dbTotal - leaving + steady);

        var result = LicenseLimitEvaluator.EvaluateAmount(featureCode, limit, used, arriving);

        if (result.Allowed)
        {
            return;
        }

        await _exceededReporter.ReportAsync(holderId, applicationId, result, LicenseLimitEvaluator.ToReportedAmount(arriving), entitlements.Enforced, cancellationToken);

        if (!entitlements.Enforced)
        {
            return;
        }

        var rejected = new List<LicenseCapacitySumChange>();
        var running = used;

        foreach (var change in increasing)
        {
            var value = change.GetContribution(holderId, false);

            if (limit is { } available && running + value <= available)
            {
                running += value;

                continue;
            }

            rejected.Add(change);
        }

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
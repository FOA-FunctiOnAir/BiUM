using BiUM.Contract.Models;
using BiUM.Core.Authorization;
using BiUM.Core.Caching.Redis;
using BiUM.Core.Constants;
using BiUM.Core.Licensing;
using BiUM.Infrastructure.Common.Services;
using BiUM.Specialized.Database;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace BiUM.Specialized.Services.Licensing;

public sealed class LicenseService : ILicenseService
{
    private readonly LicenseEntitlementStore _store;
    private readonly ICorrelationContextAccessor _correlationContextAccessor;
    private readonly IDateTimeService _dateTimeService;
    private readonly IServiceProvider _serviceProvider;
    private readonly ILogger<LicenseService> _logger;
    private readonly LicenseExceededReporter _exceededReporter;
    private readonly IRedisClient? _redisClient;

    public LicenseService(
        LicenseEntitlementStore store,
        ICorrelationContextAccessor correlationContextAccessor,
        IDateTimeService dateTimeService,
        IServiceProvider serviceProvider,
        ILogger<LicenseService> logger,
        LicenseExceededReporter exceededReporter,
        IRedisClient? redisClient = null)
    {
        _store = store;
        _correlationContextAccessor = correlationContextAccessor;
        _dateTimeService = dateTimeService;
        _serviceProvider = serviceProvider;
        _logger = logger;
        _exceededReporter = exceededReporter;
        _redisClient = redisClient;
    }

    private CorrelationContext Context => _correlationContextAccessor.CorrelationContext ?? CorrelationContext.Empty;

    public static bool IsExemptHolder(Guid holderId)
    {
        return holderId == Guid.Empty || holderId == Ids.Customer.System.Id;
    }

    public async Task<HolderEntitlements> GetEntitlementsAsync(Guid holderId, CancellationToken cancellationToken)
    {
        var entitlements = await _store.GetEntitlementsAsync(holderId);

        return entitlements ?? HolderEntitlements.CreateUnavailable(holderId);
    }

    public async Task<IReadOnlyList<LicensePackageContent>> GetPackageContentsAsync(CancellationToken cancellationToken)
    {
        var contents = await _store.GetPackageContentsAsync();

        return contents ?? [];
    }

    public async Task<LicenseCheckResult> CheckCapacityAsync(string featureCode, long requested, Guid? holderId, CancellationToken cancellationToken)
    {
        var holder = holderId ?? Context.TenantId ?? Guid.Empty;

        if (IsExemptHolder(holder))
        {
            return LicenseCheckResult.Allow(featureCode);
        }

        var entitlements = await _store.GetEntitlementsAsync(holder);

        if (entitlements is null)
        {
            _logger.LogWarning("Licence entitlements unavailable for holder {HolderId}; capacity {FeatureCode} is allowed", holder, featureCode);

            return LicenseCheckResult.Allow(featureCode);
        }

        var statusResult = LicenseLimitEvaluator.EvaluateStatus(featureCode, entitlements.GetEffectiveStatus(_dateTimeService.Now), true);

        if (!statusResult.Allowed)
        {
            return await ApplyEnforcementAsync(entitlements, holder, Context.ApplicationId, statusResult, requested, cancellationToken);
        }

        var used = await CountUsageAsync(featureCode, holder, cancellationToken);

        var result = LicenseLimitEvaluator.Evaluate(featureCode, entitlements.FindLimit(featureCode, Context.ApplicationId), used, requested);

        return await ApplyEnforcementAsync(entitlements, holder, Context.ApplicationId, result, requested, cancellationToken);
    }

    public async Task<LicenseCheckResult> CheckCapacityAsync(Guid holderId, string featureCode, decimal additional, CancellationToken cancellationToken)
    {
        if (IsExemptHolder(holderId))
        {
            return LicenseCheckResult.Allow(featureCode);
        }

        var entitlements = await _store.GetEntitlementsAsync(holderId);

        if (entitlements is null)
        {
            _logger.LogWarning("Licence entitlements unavailable for holder {HolderId}; capacity {FeatureCode} is allowed", holderId, featureCode);

            return LicenseCheckResult.Allow(featureCode);
        }

        var requested = LicenseLimitEvaluator.ToReportedAmount(additional);

        var statusResult = LicenseLimitEvaluator.EvaluateStatus(featureCode, entitlements.GetEffectiveStatus(_dateTimeService.Now), true);

        if (!statusResult.Allowed)
        {
            return await ApplyEnforcementAsync(entitlements, holderId, Context.ApplicationId, statusResult, requested, cancellationToken);
        }

        var limit = entitlements.FindLimit(featureCode, Context.ApplicationId);

        if (additional <= 0 || limit is { } knownLimit && HolderEntitlementsExtensions.IsUnlimited(knownLimit))
        {
            return LicenseCheckResult.Allow(featureCode, limit ?? 0);
        }

        var used = await SumUsageAsync(featureCode, holderId, cancellationToken);

        var result = LicenseLimitEvaluator.EvaluateAmount(featureCode, limit, used, additional);

        return await ApplyEnforcementAsync(entitlements, holderId, Context.ApplicationId, result, requested, cancellationToken);
    }

    public Task<LicenseCheckResult> CheckQuotaAsync(string featureCode, long amount, LicenseScope scope, CancellationToken cancellationToken)
    {
        return ProcessQuotaAsync(featureCode, amount, scope, false, cancellationToken);
    }

    public Task<LicenseCheckResult> ConsumeQuotaAsync(string featureCode, long amount, LicenseScope scope, CancellationToken cancellationToken)
    {
        return ProcessQuotaAsync(featureCode, amount, scope, true, cancellationToken);
    }

    public async Task<bool> HasFeatureAsync(string featureCode, CancellationToken cancellationToken)
    {
        var holder = Context.TenantId ?? Guid.Empty;

        if (holder == Guid.Empty)
        {
            return false;
        }

        if (IsExemptHolder(holder))
        {
            return true;
        }

        var entitlements = await GetEntitlementsAsync(holder, cancellationToken);

        var status = entitlements.GetEffectiveStatus(_dateTimeService.Now);

        var hasFeature = status is not (LicenseStatus.Suspended or LicenseStatus.Passive) && entitlements.HasFlagFeature(featureCode);

        if (hasFeature)
        {
            return true;
        }

        if (entitlements.Enforced || entitlements.Status == LicenseStatus.None)
        {
            return false;
        }

        await _exceededReporter.ReportAsync(holder, Context.ApplicationId, LicenseCheckResult.Deny(featureCode, LicenseMessageCodes.FeatureRequired), 1, false, cancellationToken);

        return true;
    }

    public Task ReportExceededAsync(Guid holderId, Guid? applicationId, LicenseCheckResult result, long requested, bool enforced, CancellationToken cancellationToken)
    {
        return _exceededReporter.ReportAsync(holderId, applicationId, result, requested, enforced, cancellationToken);
    }

    public Task InvalidateAsync(Guid holderId, CancellationToken cancellationToken)
    {
        return _store.InvalidateHolderAsync(holderId);
    }

    public async Task<long> CountUsageAsync(string featureCode, Guid holderId, CancellationToken cancellationToken)
    {
        var registrations = _serviceProvider.GetServices<LicenseCapacityRegistration>()
            .Where(r => string.Equals(r.FeatureCode, featureCode, StringComparison.OrdinalIgnoreCase))
            .ToList();

        if (registrations.Count == 0)
        {
            return 0;
        }

        if (_serviceProvider.GetService<IDbContext>() is not DbContext dbContext)
        {
            return 0;
        }

        long used = 0;

        foreach (var registration in registrations.Where(r => dbContext.Model.FindEntityType(r.EntityType) is not null))
        {
            used += await registration.CountAsync(dbContext, holderId, cancellationToken);
        }

        return used;
    }

    public async Task<decimal> SumUsageAsync(string featureCode, Guid holderId, CancellationToken cancellationToken)
    {
        var registrations = _serviceProvider.GetServices<LicenseCapacitySumRegistration>()
            .Where(r => string.Equals(r.FeatureCode, featureCode, StringComparison.OrdinalIgnoreCase))
            .ToList();

        if (registrations.Count == 0)
        {
            return await CountUsageAsync(featureCode, holderId, cancellationToken);
        }

        if (_serviceProvider.GetService<IDbContext>() is not DbContext dbContext)
        {
            return 0;
        }

        decimal used = 0;

        foreach (var registration in registrations.Where(r => dbContext.Model.FindEntityType(r.EntityType) is not null))
        {
            used += await registration.SumAsync(dbContext, holderId, cancellationToken);
        }

        return used;
    }

    private async Task<LicenseCheckResult> ProcessQuotaAsync(string featureCode, long amount, LicenseScope scope, bool consume, CancellationToken cancellationToken)
    {
        var context = Context;
        var holder = context.TenantId ?? Guid.Empty;

        if (IsExemptHolder(holder))
        {
            return LicenseCheckResult.Allow(featureCode);
        }

        var entitlements = await _store.GetEntitlementsAsync(holder);

        if (entitlements is null)
        {
            _logger.LogWarning("Licence entitlements unavailable for holder {HolderId}; quota {FeatureCode} is allowed", holder, featureCode);

            return LicenseCheckResult.Allow(featureCode);
        }

        var now = _dateTimeService.Now;

        var statusResult = LicenseLimitEvaluator.EvaluateStatus(featureCode, entitlements.GetEffectiveStatus(now), true);

        if (!statusResult.Allowed)
        {
            return await ApplyEnforcementAsync(entitlements, holder, context.ApplicationId, statusResult, amount, cancellationToken);
        }

        var limitEntry = entitlements.FindLimitEntry(featureCode, context.ApplicationId);
        var limit = limitEntry?.Quantity;
        var effectiveScope = limitEntry?.Scope ?? scope;
        var period = limitEntry?.Period ?? LicenseQuotaPeriod.Monthly;

        if (_redisClient is null)
        {
            _logger.LogWarning("Redis is not enabled; quota {FeatureCode} cannot be counted and is allowed", featureCode);

            return LicenseCheckResult.Allow(featureCode, limit ?? 0);
        }

        var key = LicenseCacheKeys.Quota(featureCode, effectiveScope, holder, context.ApplicationId, context.User?.Id, now, period);
        var userQuota = entitlements.FindUserQuota(featureCode, context.ApplicationId, context.User?.Id, context.User?.RoleType);

        if (!consume)
        {
            var used = await ReadCounterAsync(key);

            var checkResult = LicenseLimitEvaluator.Evaluate(featureCode, limit, used, amount);

            var poolResult = await ApplyEnforcementAsync(entitlements, holder, context.ApplicationId, checkResult, amount, cancellationToken);

            if (!poolResult.Allowed || userQuota is null)
            {
                return poolResult;
            }

            var userUsed = await ReadCounterAsync(GetUserQuotaKey(userQuota, featureCode, holder, context, now));

            var userResult = EvaluateUserQuota(featureCode, userQuota, userUsed, amount);

            return SelectTighter(poolResult, userResult);
        }

        var total = await _redisClient.IncrementAsync(key, amount, LicenseCacheKeys.QuotaExpiry(now, period), cancellationToken);

        var evaluation = LicenseLimitEvaluator.Evaluate(featureCode, limit, total - amount, amount);

        var consumeResult = new LicenseCheckResult
        {
            Allowed = evaluation.Allowed,
            FeatureCode = featureCode,
            Limit = evaluation.Limit,
            Used = total,
            MessageCode = evaluation.MessageCode
        };

        var poolConsumeResult = await ApplyEnforcementAsync(entitlements, holder, context.ApplicationId, consumeResult, amount, cancellationToken);

        var userTotal = await TrackUserUsageAsync(entitlements, userQuota, featureCode, holder, context, amount, now, cancellationToken);

        if (!poolConsumeResult.Allowed || userQuota is null || userTotal is null)
        {
            return poolConsumeResult;
        }

        var userConsumeResult = EvaluateUserQuota(featureCode, userQuota, userTotal.Value - amount, amount);

        return userConsumeResult.Allowed ? poolConsumeResult : new LicenseCheckResult
        {
            Allowed = false,
            FeatureCode = featureCode,
            Limit = userQuota.Limit,
            Used = userTotal.Value,
            MessageCode = LicenseMessageCodes.UserQuotaExceeded
        };
    }

    private static string GetUserQuotaKey(LicenseUserQuota userQuota, string featureCode, Guid holder, CorrelationContext context, DateTime now)
    {
        return userQuota.TargetType == LicenseUserQuotaTargetType.RoleType && userQuota.Shared
            ? LicenseCacheKeys.UserQuotaRoleType(featureCode, holder, userQuota.ApplicationId, userQuota.TargetId, now)
            : LicenseCacheKeys.UserQuotaUser(featureCode, holder, userQuota.ApplicationId, context.User?.Id ?? Guid.Empty, now);
    }

    private static LicenseCheckResult EvaluateUserQuota(string featureCode, LicenseUserQuota userQuota, long used, long amount)
    {
        if (HolderEntitlementsExtensions.IsUnlimited(userQuota.Limit) || used + amount <= userQuota.Limit)
        {
            return LicenseCheckResult.Allow(featureCode, userQuota.Limit, used);
        }

        return LicenseCheckResult.Deny(featureCode, LicenseMessageCodes.UserQuotaExceeded, userQuota.Limit, used);
    }

    private static LicenseCheckResult SelectTighter(LicenseCheckResult poolResult, LicenseCheckResult userResult)
    {
        if (!userResult.Allowed)
        {
            return userResult;
        }

        if (HolderEntitlementsExtensions.IsUnlimited(userResult.Limit))
        {
            return poolResult;
        }

        if (poolResult.Limit <= 0 && !HolderEntitlementsExtensions.IsUnlimited(poolResult.Limit))
        {
            return poolResult;
        }

        var poolRemaining = HolderEntitlementsExtensions.IsUnlimited(poolResult.Limit) ? long.MaxValue : poolResult.Limit - poolResult.Used;
        var userRemaining = userResult.Limit - userResult.Used;

        return userRemaining < poolRemaining ? userResult : poolResult;
    }

    private async Task<long?> TrackUserUsageAsync(
        HolderEntitlements entitlements,
        LicenseUserQuota? userQuota,
        string featureCode,
        Guid holder,
        CorrelationContext context,
        long amount,
        DateTime now,
        CancellationToken cancellationToken)
    {
        if (entitlements.HolderType == LicenseHolderType.Individual || context.ApplicationId == Guid.Empty || context.User?.Id is not { } userId || userId == Guid.Empty)
        {
            return null;
        }

        var expiry = LicenseCacheKeys.QuotaExpiry(now, LicenseQuotaPeriod.Monthly);

        try
        {
            var userTotal = await _redisClient!.IncrementAsync(LicenseCacheKeys.UserQuotaUser(featureCode, holder, context.ApplicationId, userId, now), amount, expiry, cancellationToken);

            long? roleTypeTotal = null;

            if (context.User.RoleType is { } roleType && roleType != Guid.Empty)
            {
                roleTypeTotal = await _redisClient.IncrementAsync(LicenseCacheKeys.UserQuotaRoleType(featureCode, holder, context.ApplicationId, roleType, now), amount, expiry, cancellationToken);
            }

            return userQuota is { TargetType: LicenseUserQuotaTargetType.RoleType, Shared: true } ? roleTypeTotal : userTotal;
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "User quota usage of {FeatureCode} could not be counted for holder {HolderId}", featureCode, holder);

            return null;
        }
    }

    private async Task<LicenseCheckResult> ApplyEnforcementAsync(
        HolderEntitlements entitlements,
        Guid holderId,
        Guid? applicationId,
        LicenseCheckResult result,
        long requested,
        CancellationToken cancellationToken)
    {
        if (result.Allowed)
        {
            return result;
        }

        await _exceededReporter.ReportAsync(holderId, applicationId, result, requested, entitlements.Enforced, cancellationToken);

        return entitlements.Enforced ? result : LicenseCheckResult.Observe(result);
    }

    private async Task<long> ReadCounterAsync(string key)
    {
        var raw = await _redisClient!.GetRawAsync(key);

        if (string.IsNullOrWhiteSpace(raw))
        {
            return 0;
        }

        return long.TryParse(raw.Trim('"'), NumberStyles.Integer, CultureInfo.InvariantCulture, out var value) ? value : 0;
    }
}
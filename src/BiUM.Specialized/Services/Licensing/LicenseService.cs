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
    private readonly IRedisClient? _redisClient;

    public LicenseService(
        LicenseEntitlementStore store,
        ICorrelationContextAccessor correlationContextAccessor,
        IDateTimeService dateTimeService,
        IServiceProvider serviceProvider,
        ILogger<LicenseService> logger,
        IRedisClient? redisClient = null)
    {
        _store = store;
        _correlationContextAccessor = correlationContextAccessor;
        _dateTimeService = dateTimeService;
        _serviceProvider = serviceProvider;
        _logger = logger;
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

        return entitlements ?? HolderEntitlements.Empty(holderId);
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
            return statusResult;
        }

        var used = await CountUsageAsync(featureCode, holder, cancellationToken);

        return LicenseLimitEvaluator.Evaluate(featureCode, entitlements.FindLimit(featureCode, Context.ApplicationId), used, requested);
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

        if (status is LicenseStatus.Suspended or LicenseStatus.Passive)
        {
            return false;
        }

        return entitlements.HasFlagFeature(featureCode);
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
            return statusResult;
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

        if (!consume)
        {
            var used = await ReadCounterAsync(key);

            return LicenseLimitEvaluator.Evaluate(featureCode, limit, used, amount);
        }

        var total = await _redisClient.IncrementAsync(key, amount, LicenseCacheKeys.QuotaExpiry(now, period), cancellationToken);

        var evaluation = LicenseLimitEvaluator.Evaluate(featureCode, limit, total - amount, amount);

        return new LicenseCheckResult
        {
            Allowed = evaluation.Allowed,
            FeatureCode = featureCode,
            Limit = evaluation.Limit,
            Used = total,
            MessageCode = evaluation.MessageCode
        };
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
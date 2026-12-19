using System;
using System.Linq;

namespace BiUM.Core.Licensing;

public static class HolderEntitlementsExtensions
{
    public static LicenseStatus GetEffectiveStatus(this HolderEntitlements entitlements, DateTime utcNow)
    {
        if (entitlements.StatusValidUntil is not { } validUntil || utcNow < validUntil)
        {
            return entitlements.Status;
        }

        return entitlements.NextStatus ?? GetFollowingStatus(entitlements.Status);
    }

    public static LicenseStatus GetFollowingStatus(LicenseStatus status)
    {
        return status switch
        {
            LicenseStatus.Active => LicenseStatus.ReadOnly,
            LicenseStatus.ReadOnly => LicenseStatus.Suspended,
            LicenseStatus.Suspended => LicenseStatus.Passive,
            _ => status
        };
    }

    public static long GetLimit(this HolderEntitlements entitlements, string featureCode, Guid? applicationId)
    {
        return entitlements.FindLimit(featureCode, applicationId) ?? 0;
    }

    public static long? FindLimit(this HolderEntitlements entitlements, string featureCode, Guid? applicationId)
    {
        return entitlements.FindLimitEntry(featureCode, applicationId)?.Quantity;
    }

    public static EntitlementLimit? FindLimitEntry(this HolderEntitlements entitlements, string featureCode, Guid? applicationId)
    {
        if (applicationId is { } appId && appId != Guid.Empty)
        {
            var appLimit = entitlements.Limits.FirstOrDefault(l =>
                string.Equals(l.FeatureCode, featureCode, StringComparison.OrdinalIgnoreCase) && l.ApplicationId == appId);

            if (appLimit is not null)
            {
                return appLimit;
            }
        }

        return entitlements.Limits.FirstOrDefault(l =>
            string.Equals(l.FeatureCode, featureCode, StringComparison.OrdinalIgnoreCase) && l.ApplicationId is null);
    }

    public static LicenseUserQuota? FindUserQuota(this HolderEntitlements entitlements, string featureCode, Guid? applicationId, Guid? userId, Guid? roleType)
    {
        if (applicationId is not { } appId || appId == Guid.Empty || entitlements.UserQuotas.Count == 0)
        {
            return null;
        }

        var candidates = entitlements.UserQuotas
            .Where(q => q.ApplicationId == appId && string.Equals(q.FeatureCode, featureCode, StringComparison.OrdinalIgnoreCase))
            .ToList();

        if (userId is { } uId && uId != Guid.Empty)
        {
            var userQuota = candidates.FirstOrDefault(q => q.TargetType == LicenseUserQuotaTargetType.User && q.TargetId == uId);

            if (userQuota is not null)
            {
                return userQuota;
            }
        }

        if (roleType is { } rType && rType != Guid.Empty)
        {
            return candidates.FirstOrDefault(q => q.TargetType == LicenseUserQuotaTargetType.RoleType && q.TargetId == rType);
        }

        return null;
    }

    public static LicenseScope GetEffectiveQuotaScope(this HolderEntitlements entitlements, string featureCode, Guid? applicationId, LicenseScope requestedScope)
    {
        return entitlements.FindLimitEntry(featureCode, applicationId)?.Scope ?? requestedScope;
    }

    public static bool HasPackage(this HolderEntitlements entitlements, Guid packageId, Guid? applicationId)
    {
        if (entitlements.PackageIds.Contains(packageId))
        {
            return true;
        }

        return applicationId is { } appId
            && appId != Guid.Empty
            && entitlements.ApplicationPackages.Any(p => p.PackageId == packageId && p.ApplicationId == appId);
    }

    public static bool IsUnlimited(long limit)
    {
        return limit < 0;
    }

    public static bool HasFlagFeature(this HolderEntitlements entitlements, string featureCode)
    {
        return entitlements.FlagFeatures.Any(f => string.Equals(f, featureCode, StringComparison.OrdinalIgnoreCase));
    }

    public static string? GetStatusDeniedMessageCode(LicenseStatus effectiveStatus, bool writeOperation)
    {
        return effectiveStatus switch
        {
            LicenseStatus.Suspended => LicenseMessageCodes.Suspended,
            LicenseStatus.Passive => LicenseMessageCodes.Passive,
            LicenseStatus.ReadOnly when writeOperation => LicenseMessageCodes.ReadOnly,
            _ => null
        };
    }
}
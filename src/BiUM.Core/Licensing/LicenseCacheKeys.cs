using System;
using System.Globalization;

namespace BiUM.Core.Licensing;

public static class LicenseCacheKeys
{
    public const string HolderEntitlementsPrefix = "biapp:subscription:holder-entitlements:";
    public const string PackageContents = "biapp:subscription:package-contents";
    public const string QuotaPrefix = "biapp:subscription:quota:";
    public const string UserQuotaPrefix = "biapp:subscription:quota-user:";
    public const string ExceededReportPrefix = "bium:license-exceeded:";
    public const string LastKnownPrefix = "bium:license-last:";

    public static readonly TimeSpan RedisTtl = TimeSpan.FromHours(12);
    public static readonly TimeSpan MemoryTtl = TimeSpan.FromSeconds(60);
    public static readonly TimeSpan LastKnownTtl = TimeSpan.FromDays(30);
    public static readonly TimeSpan QuotaRetentionAfterMonth = TimeSpan.FromDays(35);
    public static readonly TimeSpan QuotaRetentionAfterDay = TimeSpan.FromDays(2);

    public static string HolderEntitlements(Guid holderId)
    {
        return $"{HolderEntitlementsPrefix}{holderId}";
    }

    public static string LastKnown(string key)
    {
        return $"{LastKnownPrefix}{key}";
    }

    public static string Quota(string featureCode, Guid holderId, Guid? applicationId, Guid? userId, DateTime utcNow)
    {
        return Quota(featureCode, holderId, applicationId, userId, utcNow, LicenseQuotaPeriod.Monthly);
    }

    public static string Quota(string featureCode, Guid holderId, Guid? applicationId, Guid? userId, DateTime utcNow, LicenseQuotaPeriod period)
    {
        var application = applicationId is { } appId && appId != Guid.Empty ? appId.ToString() : "-";
        var user = userId is { } uId && uId != Guid.Empty ? uId.ToString() : "-";

        return $"{QuotaPrefix}{featureCode}:{holderId}:{application}:{user}:{QuotaPeriodKey(utcNow, period)}";
    }

    public static string Quota(string featureCode, LicenseScope scope, Guid holderId, Guid? applicationId, Guid? userId, DateTime utcNow)
    {
        return Quota(featureCode, scope, holderId, applicationId, userId, utcNow, LicenseQuotaPeriod.Monthly);
    }

    public static string Quota(string featureCode, LicenseScope scope, Guid holderId, Guid? applicationId, Guid? userId, DateTime utcNow, LicenseQuotaPeriod period)
    {
        var useApplication = scope is LicenseScope.HolderApplication or LicenseScope.UserApplication;
        var useUser = scope is LicenseScope.User or LicenseScope.UserApplication;

        return Quota(featureCode, holderId, useApplication ? applicationId : null, useUser ? userId : null, utcNow, period);
    }

    public static string UserQuotaUser(string featureCode, Guid holderId, Guid applicationId, Guid userId, DateTime utcNow)
    {
        return $"{UserQuotaPrefix}{featureCode}:{holderId}:{applicationId}:u:{userId}:{QuotaPeriodKey(utcNow, LicenseQuotaPeriod.Monthly)}";
    }

    public static string UserQuotaRoleType(string featureCode, Guid holderId, Guid applicationId, Guid roleType, DateTime utcNow)
    {
        return $"{UserQuotaPrefix}{featureCode}:{holderId}:{applicationId}:r:{roleType}:{QuotaPeriodKey(utcNow, LicenseQuotaPeriod.Monthly)}";
    }

    public static string UserQuotaHolderPattern(Guid holderId, DateTime utcNow)
    {
        return $"{UserQuotaPrefix}*:{holderId}:*:{QuotaPeriodKey(utcNow, LicenseQuotaPeriod.Monthly)}";
    }

    public static string ExceededReport(Guid holderId, string featureCode, Guid? applicationId, DateTime utcNow)
    {
        var application = applicationId is { } appId && appId != Guid.Empty ? appId.ToString() : "-";

        return $"{ExceededReportPrefix}{featureCode}:{holderId}:{application}:{utcNow.ToString("yyyyMMddHH", CultureInfo.InvariantCulture)}";
    }

    public static string QuotaPeriodKey(DateTime utcNow, LicenseQuotaPeriod period)
    {
        var format = period == LicenseQuotaPeriod.Daily ? "yyyyMMdd" : "yyyyMM";

        return utcNow.ToString(format, CultureInfo.InvariantCulture);
    }

    public static TimeSpan QuotaExpiry(DateTime utcNow)
    {
        return QuotaExpiry(utcNow, LicenseQuotaPeriod.Monthly);
    }

    public static TimeSpan QuotaExpiry(DateTime utcNow, LicenseQuotaPeriod period)
    {
        DateTime expiresAt;

        if (period == LicenseQuotaPeriod.Daily)
        {
            expiresAt = new DateTime(utcNow.Year, utcNow.Month, utcNow.Day, 0, 0, 0, DateTimeKind.Utc).AddDays(1).Add(QuotaRetentionAfterDay);
        }
        else
        {
            expiresAt = new DateTime(utcNow.Year, utcNow.Month, 1, 0, 0, 0, DateTimeKind.Utc).AddMonths(1).Add(QuotaRetentionAfterMonth);
        }

        return expiresAt - DateTime.SpecifyKind(utcNow, DateTimeKind.Utc);
    }
}
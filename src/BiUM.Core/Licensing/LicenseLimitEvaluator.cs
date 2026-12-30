namespace BiUM.Core.Licensing;

public static class LicenseLimitEvaluator
{
    public static LicenseCheckResult Evaluate(string featureCode, long? limit, long used, long requested)
    {
        if (limit is null)
        {
            return requested <= 0
                ? LicenseCheckResult.Allow(featureCode, 0, used)
                : LicenseCheckResult.Deny(featureCode, LicenseMessageCodes.FeatureRequired, 0, used);
        }

        if (HolderEntitlementsExtensions.IsUnlimited(limit.Value) || used + requested <= limit.Value)
        {
            return LicenseCheckResult.Allow(featureCode, limit.Value, used);
        }

        return LicenseCheckResult.Deny(featureCode, LicenseMessageCodes.LimitExceeded, limit.Value, used);
    }

    public static LicenseCheckResult EvaluateAmount(string featureCode, long? limit, decimal used, decimal requested)
    {
        var reportedUsed = ToReportedAmount(used);

        if (limit is null)
        {
            return requested <= 0
                ? LicenseCheckResult.Allow(featureCode, 0, reportedUsed)
                : LicenseCheckResult.Deny(featureCode, LicenseMessageCodes.FeatureRequired, 0, reportedUsed);
        }

        if (HolderEntitlementsExtensions.IsUnlimited(limit.Value) || requested <= 0 || used + requested <= limit.Value)
        {
            return LicenseCheckResult.Allow(featureCode, limit.Value, reportedUsed);
        }

        return LicenseCheckResult.Deny(featureCode, LicenseMessageCodes.LimitExceeded, limit.Value, reportedUsed);
    }

    public static long ToReportedAmount(decimal amount)
    {
        if (amount <= 0)
        {
            return 0;
        }

        return amount >= long.MaxValue ? long.MaxValue : (long)decimal.Ceiling(amount);
    }

    public static LicenseCheckResult EvaluateStatus(string? featureCode, LicenseStatus effectiveStatus, bool writeOperation)
    {
        var messageCode = HolderEntitlementsExtensions.GetStatusDeniedMessageCode(effectiveStatus, writeOperation);

        return messageCode is null
            ? LicenseCheckResult.Allow(featureCode)
            : LicenseCheckResult.Deny(featureCode, messageCode);
    }
}
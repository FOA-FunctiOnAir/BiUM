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

    public static LicenseCheckResult EvaluateStatus(string? featureCode, LicenseStatus effectiveStatus, bool writeOperation)
    {
        var messageCode = HolderEntitlementsExtensions.GetStatusDeniedMessageCode(effectiveStatus, writeOperation);

        return messageCode is null
            ? LicenseCheckResult.Allow(featureCode)
            : LicenseCheckResult.Deny(featureCode, messageCode);
    }
}
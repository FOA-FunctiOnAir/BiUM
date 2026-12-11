namespace BiUM.Core.Licensing;

public sealed class LicenseCheckResult
{
    public bool Allowed { get; init; }
    public string? FeatureCode { get; init; }
    public long Limit { get; init; }
    public long Used { get; init; }
    public string? MessageCode { get; init; }

    public static LicenseCheckResult Allow(string? featureCode, long limit = 0, long used = 0)
    {
        return new LicenseCheckResult
        {
            Allowed = true,
            FeatureCode = featureCode,
            Limit = limit,
            Used = used
        };
    }

    public static LicenseCheckResult Deny(string? featureCode, string messageCode, long limit = 0, long used = 0)
    {
        return new LicenseCheckResult
        {
            Allowed = false,
            FeatureCode = featureCode,
            Limit = limit,
            Used = used,
            MessageCode = messageCode
        };
    }
}
namespace BiUM.Core.Licensing;

public sealed class LicenseUsageDto
{
    public required string FeatureCode { get; init; }
    public long Used { get; init; }
    public decimal? UsedAmount { get; init; }
}
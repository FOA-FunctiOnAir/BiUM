using System;

namespace BiUM.Core.Licensing;

public sealed class EntitlementLimit
{
    public required string FeatureCode { get; init; }
    public Guid? ApplicationId { get; init; }
    public long Quantity { get; init; }
    public LicenseScope? Scope { get; init; }
    public LicenseQuotaPeriod? Period { get; init; }
}
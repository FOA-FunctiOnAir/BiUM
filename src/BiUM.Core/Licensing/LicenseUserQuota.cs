using System;

namespace BiUM.Core.Licensing;

public sealed class LicenseUserQuota
{
    public required string FeatureCode { get; init; }
    public Guid ApplicationId { get; init; }
    public LicenseUserQuotaTargetType TargetType { get; init; }
    public Guid TargetId { get; init; }
    public long Limit { get; init; }
    public bool Shared { get; init; }
}
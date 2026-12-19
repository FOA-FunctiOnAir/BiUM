using System;
using System.Collections.Generic;

namespace BiUM.Core.Licensing;

public sealed class HolderEntitlements
{
    public Guid HolderId { get; init; }
    public LicenseHolderType HolderType { get; init; }
    public LicenseStatus Status { get; init; }
    public DateTime? StatusValidUntil { get; init; }
    public LicenseStatus? NextStatus { get; init; }
    public IReadOnlyList<Guid> PackageIds { get; init; } = [];
    public IReadOnlyList<string> FlagFeatures { get; init; } = [];
    public IReadOnlyList<EntitlementLimit> Limits { get; init; } = [];
    public IReadOnlyList<EntitlementPackage> ApplicationPackages { get; init; } = [];
    public IReadOnlyList<LicenseUserQuota> UserQuotas { get; init; } = [];
    public bool Enforced { get; init; } = true;

    public static HolderEntitlements Empty(Guid holderId)
    {
        return new HolderEntitlements
        {
            HolderId = holderId,
            Status = LicenseStatus.None
        };
    }
}
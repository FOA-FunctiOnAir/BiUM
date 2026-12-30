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
    public bool Stale { get; init; }
    public bool Unavailable { get; init; }

    public static HolderEntitlements CreateUnavailable(Guid holderId)
    {
        return new HolderEntitlements
        {
            HolderId = holderId,
            Status = LicenseStatus.None,
            Enforced = false,
            Unavailable = true
        };
    }

    public HolderEntitlements AsStale()
    {
        return new HolderEntitlements
        {
            HolderId = HolderId,
            HolderType = HolderType,
            Status = Status,
            StatusValidUntil = StatusValidUntil,
            NextStatus = NextStatus,
            PackageIds = PackageIds,
            FlagFeatures = FlagFeatures,
            Limits = Limits,
            ApplicationPackages = ApplicationPackages,
            UserQuotas = UserQuotas,
            Enforced = Enforced,
            Stale = true,
            Unavailable = Unavailable
        };
    }

    public static HolderEntitlements Empty(Guid holderId)
    {
        return new HolderEntitlements
        {
            HolderId = holderId,
            Status = LicenseStatus.None
        };
    }
}
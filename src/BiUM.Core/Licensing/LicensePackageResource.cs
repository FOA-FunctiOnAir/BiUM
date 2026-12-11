using System;

namespace BiUM.Core.Licensing;

public sealed class LicensePackageResource
{
    public Guid ResourceId { get; init; }
    public Guid? ActionId { get; init; }
}
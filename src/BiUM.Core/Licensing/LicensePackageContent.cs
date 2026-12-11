using System;
using System.Collections.Generic;

namespace BiUM.Core.Licensing;

public sealed class LicensePackageContent
{
    public Guid PackageId { get; init; }
    public Guid ProductId { get; init; }
    public IReadOnlyList<LicensePackageResource> Resources { get; init; } = [];
}
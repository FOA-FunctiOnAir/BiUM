using System;

namespace BiUM.Core.Licensing;

public sealed class EntitlementPackage
{
    public Guid PackageId { get; init; }
    public Guid ApplicationId { get; init; }
}
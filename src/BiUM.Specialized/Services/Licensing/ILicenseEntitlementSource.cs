using BiUM.Core.Licensing;
using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace BiUM.Specialized.Services.Licensing;

public interface ILicenseEntitlementSource
{
    Task<HolderEntitlements?> FetchEntitlementsAsync(Guid holderId, CancellationToken cancellationToken);

    Task<IReadOnlyList<LicensePackageContent>?> FetchPackageContentsAsync(CancellationToken cancellationToken);
}
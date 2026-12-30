using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace BiUM.Core.Licensing;

public interface ILicenseService
{
    Task<HolderEntitlements> GetEntitlementsAsync(Guid holderId, CancellationToken cancellationToken);

    Task<IReadOnlyList<LicensePackageContent>> GetPackageContentsAsync(CancellationToken cancellationToken);

    Task<LicenseCheckResult> CheckCapacityAsync(string featureCode, long requested, Guid? holderId, CancellationToken cancellationToken);

    Task<LicenseCheckResult> CheckCapacityAsync(Guid holderId, string featureCode, decimal additional, CancellationToken cancellationToken);

    Task<LicenseCheckResult> CheckQuotaAsync(string featureCode, long amount, LicenseScope scope, CancellationToken cancellationToken);

    Task<LicenseCheckResult> ConsumeQuotaAsync(string featureCode, long amount, LicenseScope scope, CancellationToken cancellationToken);

    Task ReportExceededAsync(Guid holderId, Guid? applicationId, LicenseCheckResult result, long requested, bool enforced, CancellationToken cancellationToken);

    Task<bool> HasFeatureAsync(string featureCode, CancellationToken cancellationToken);

    Task InvalidateAsync(Guid holderId, CancellationToken cancellationToken);
}
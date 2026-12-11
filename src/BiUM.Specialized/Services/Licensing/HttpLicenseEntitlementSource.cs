using BiUM.Core.Constants;
using BiUM.Core.HttpClients;
using BiUM.Core.Licensing;
using Microsoft.Extensions.Logging;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace BiUM.Specialized.Services.Licensing;

public sealed class HttpLicenseEntitlementSource : ILicenseEntitlementSource
{
    private readonly IHttpClientsService _httpClientsService;
    private readonly ILogger<HttpLicenseEntitlementSource> _logger;

    public HttpLicenseEntitlementSource(IHttpClientsService httpClientsService, ILogger<HttpLicenseEntitlementSource> logger)
    {
        _httpClientsService = httpClientsService;
        _logger = logger;
    }

    public async Task<HolderEntitlements?> FetchEntitlementsAsync(Guid holderId, CancellationToken cancellationToken)
    {
        var response = await _httpClientsService.CallService<HolderEntitlements>(
            serviceId: Ids.Service.SubscriptionGetFwHolderEntitlements.Id,
            parameters: new Dictionary<string, dynamic> { ["holderId"] = holderId },
            cancellationToken: cancellationToken);

        if (!response.Success)
        {
            _logger.LogWarning(
                "Holder entitlements for {HolderId} could not be read from Subscription: {Messages}",
                holderId,
                string.Join(", ", response.Messages.Select(m => m.Code)));

            return null;
        }

        return response.Value ?? HolderEntitlements.Empty(holderId);
    }

    public async Task<IReadOnlyList<LicensePackageContent>?> FetchPackageContentsAsync(CancellationToken cancellationToken)
    {
        var response = await _httpClientsService.CallService<List<LicensePackageContent>>(
            serviceId: Ids.Service.SubscriptionGetFwPackageContents.Id,
            cancellationToken: cancellationToken);

        if (!response.Success)
        {
            _logger.LogWarning(
                "Licence package contents could not be read from Subscription: {Messages}",
                string.Join(", ", response.Messages.Select(m => m.Code)));

            return null;
        }

        return response.Value ?? [];
    }
}
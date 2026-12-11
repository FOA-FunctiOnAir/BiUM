using BiUM.Contract.Models.Api;
using BiUM.Core.Common.Attributes;
using BiUM.Core.Licensing;
using BiUM.Core.Observability;
using BiUM.Specialized.Services.Licensing;
using Microsoft.AspNetCore.Mvc;
using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace BiUM.Specialized.Common.API;

[ApiController]
[BiUMBaseRoute]
[ServiceCatalog(false)]
[ServiceCallMetric(false)]
public class LicenseController : ApiControllerBase
{
    private readonly ILicenseUsageService _licenseUsageService;

    public LicenseController(ILicenseUsageService licenseUsageService)
    {
        _licenseUsageService = licenseUsageService;
    }

    [HttpGet]
    public Task<ApiResponse<List<LicenseUsageDto>>> GetUsage([FromQuery] Guid? holderId, CancellationToken cancellationToken)
    {
        return _licenseUsageService.GetUsageAsync(holderId, cancellationToken);
    }
}
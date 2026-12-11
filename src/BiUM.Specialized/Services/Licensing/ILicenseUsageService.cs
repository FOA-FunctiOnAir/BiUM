using BiUM.Contract.Models.Api;
using BiUM.Core.Licensing;
using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace BiUM.Specialized.Services.Licensing;

public interface ILicenseUsageService
{
    Task<ApiResponse<List<LicenseUsageDto>>> GetUsageAsync(Guid? holderId, CancellationToken cancellationToken);
}
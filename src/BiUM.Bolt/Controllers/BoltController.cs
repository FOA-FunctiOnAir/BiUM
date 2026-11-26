using BiUM.Bolt.Services;
using BiUM.Contract.Models.Api;
using BiUM.Core.Observability;
using BiUM.Specialized.Common.API;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection;
using System;
using System.Threading;
using System.Threading.Tasks;

namespace BiUM.Bolt.Controllers;

[ApiController]
[BiUMBaseRoute]
[ServiceCallMetric(false)]
public class BoltController : ApiControllerBase
{
    private readonly IBoltBulkPushService _bulkPushService;
    private readonly IServiceProvider _serviceProvider;

    public BoltController(IBoltBulkPushService bulkPushService, IServiceProvider serviceProvider)
    {
        _bulkPushService = bulkPushService;
        _serviceProvider = serviceProvider;
    }

    private IBoltBaseTablesService BaseTablesService => _serviceProvider.GetRequiredService<IBoltBaseTablesService>();

    [HttpPost]
    public Task<ApiResponse<BoltBulkPushJobDto>> UpdateBoltAll(CancellationToken cancellationToken)
    {
        return _bulkPushService.StartAsync(cancellationToken);
    }

    [HttpGet]
    public Task<ApiResponse<BoltBulkPushJobDto>> GetBoltAllJob([FromQuery] Guid jobId, CancellationToken cancellationToken)
    {
        return _bulkPushService.GetAsync(jobId, cancellationToken);
    }

    [HttpPost]
    public Task<ApiResponse> UpdateBoltDomainTranslation([FromBody] BoltIdRequest request, CancellationToken cancellationToken)
    {
        return BaseTablesService.UpdateBoltDomainTranslation(request.Id, cancellationToken);
    }

    [HttpPost]
    public Task<ApiResponse> UpdateBoltDomainCrud([FromBody] BoltIdRequest request, CancellationToken cancellationToken)
    {
        return BaseTablesService.UpdateBoltDomainCrud(request.Id, cancellationToken);
    }

    [HttpPost]
    public Task<ApiResponse> UpdateBoltDomainDynamicApi([FromBody] BoltIdRequest request, CancellationToken cancellationToken)
    {
        return BaseTablesService.UpdateBoltDomainDynamicApi(request.Id, cancellationToken);
    }
}

public sealed class BoltIdRequest
{
    public Guid Id { get; set; }
}
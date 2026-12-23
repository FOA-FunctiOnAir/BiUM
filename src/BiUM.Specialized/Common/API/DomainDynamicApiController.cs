using BiUM.Contract.Models.Api;
using BiUM.Specialized.Common.DynamicApi;
using BiUM.Specialized.Services.DynamicApi;
using Microsoft.AspNetCore.Mvc;
using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace BiUM.Specialized.Common.API;

[ApiController]
[BiUMBaseRoute]
public class DomainDynamicApiController : ApiControllerBase
{
    private readonly IDynamicApiService _dynamicApiService;

    public DomainDynamicApiController(IDynamicApiService dynamicApiService)
    {
        _dynamicApiService = dynamicApiService;
    }

    [HttpPost]
    [CompensatableApi]
    public Task<ApiResponse> PublishDomainDynamicApiAsync([FromBody] PublishDomainDynamicApiCommand command, CancellationToken cancellationToken)
    {
        return _dynamicApiService.PublishDomainDynamicApiAsync(command.Id!.Value, cancellationToken);
    }

    [HttpPost]
    [CompensatableApi]
    public Task<ApiResponse<Guid>> SaveDomainDynamicApiAsync([FromBody] SaveDomainDynamicApiCommand command, CancellationToken cancellationToken)
    {
        return _dynamicApiService.SaveDomainDynamicApiAsync(command, cancellationToken);
    }

    [HttpPost]
    [CompensatableApi]
    public Task<ApiResponse> UnpublishDomainDynamicApiAsync([FromBody] UnpublishDomainDynamicApiCommand command, CancellationToken cancellationToken)
    {
        return _dynamicApiService.UnpublishDomainDynamicApiAsync(command.Id!.Value, cancellationToken);
    }

    [HttpPost]
    [CompensatableApi]
    public Task<ApiResponse> RepublishDomainDynamicApiVersionAsync([FromBody] RepublishDomainDynamicApiVersionCommand command, CancellationToken cancellationToken)
    {
        return _dynamicApiService.RepublishDomainDynamicApiVersionAsync(command.Id!.Value, cancellationToken);
    }

    [HttpPost]
    public Task<ApiResponse<DynamicApiValidationResultDto>> ValidateDomainDynamicApiAsync([FromBody] ValidateDomainDynamicApiCommand command, CancellationToken cancellationToken)
    {
        return _dynamicApiService.ValidateDomainDynamicApiAsync(command, cancellationToken);
    }

    [HttpPost]
    public Task<ApiResponse<DynamicApiTestResultDto>> TestDomainDynamicApiAsync([FromBody] TestDomainDynamicApiCommand command, CancellationToken cancellationToken)
    {
        return _dynamicApiService.TestDomainDynamicApiAsync(command, cancellationToken);
    }

    [HttpDelete]
    [CompensatableApi]
    public Task<ApiResponse> DeleteDomainDynamicApiAsync([FromBody] DeleteDomainDynamicApiCommand command, CancellationToken cancellationToken)
    {
        return _dynamicApiService.DeleteDomainDynamicApiAsync(command.Id!.Value, cancellationToken);
    }

    [HttpGet]
    public Task<ApiResponse<DomainDynamicApiDto>> GetDomainDynamicApiAsync(string id, CancellationToken cancellationToken)
    {
        Guid.TryParse(id, out var guidId);

        return _dynamicApiService.GetDomainDynamicApiAsync(guidId, cancellationToken);
    }

    [HttpGet]
    public Task<ApiResponse<DomainDynamicApiDto>> GetDomainDynamicApiByCodeAsync(string code, CancellationToken cancellationToken)
    {
        return _dynamicApiService.GetDomainDynamicApiByCodeAsync(code, cancellationToken);
    }

    [HttpGet]
    public Task<PaginatedApiResponse<DomainDynamicApisDto>> GetDomainDynamicApisAsync([FromQuery] GetDomainDynamicApisQuery query, CancellationToken cancellationToken)
    {
        return _dynamicApiService.GetDomainDynamicApisAsync(query, cancellationToken);
    }

    [HttpGet]
    public Task<ApiResponse<IReadOnlyList<DomainDynamicApiVersionsDto>>> GetDomainDynamicApiVersionsAsync(
        [FromQuery] GetDomainDynamicApiVersionsQuery query,
        CancellationToken cancellationToken)
    {
        return _dynamicApiService.GetDomainDynamicApiVersionsAsync(query.DynamicApiId, cancellationToken);
    }

    [HttpGet]
    public Task<ApiResponse<DomainDynamicApiVersionDto>> GetDomainDynamicApiVersionAsync(string id, CancellationToken cancellationToken)
    {
        Guid.TryParse(id, out var guidId);

        return _dynamicApiService.GetDomainDynamicApiVersionAsync(guidId, cancellationToken);
    }

    [HttpGet]
    public Task<ApiResponse<DynamicApiEditorMetadataDto>> GetDynamicApiEditorMetadataAsync(
        [FromQuery] GetDynamicApiEditorMetadataQuery query,
        CancellationToken cancellationToken)
    {
        return _dynamicApiService.GetDynamicApiEditorMetadataAsync(query.ApplicationId, query.MicroserviceId, cancellationToken);
    }

    [HttpGet]
    public Task<ApiResponse<IReadOnlyList<DynamicApiSelectableTableDto>>> GetDynamicApiSelectableTablesAsync(
        [FromQuery] GetDynamicApiSelectableTablesQuery query,
        CancellationToken cancellationToken)
    {
        return _dynamicApiService.GetDynamicApiSelectableTablesAsync(
            query.ApplicationId,
            query.MicroserviceId,
            cancellationToken);
    }

    [HttpGet]
    public Task<ApiResponse<IReadOnlyList<DomainDynamicApisByTableDto>>> GetDomainDynamicApisByTableAsync(
        [FromQuery] GetDomainDynamicApisByTableQuery query,
        CancellationToken cancellationToken)
    {
        return _dynamicApiService.GetDomainDynamicApisByTableAsync(
            query.Schema,
            query.TableName,
            cancellationToken);
    }
}
using BiUM.Contract.Models.Api;
using BiUM.Specialized.Common.DynamicApi;
using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace BiUM.Specialized.Services.DynamicApi;

public interface IDynamicApiService
{
    Task<ApiResponse> PublishDomainDynamicApiAsync(Guid id, CancellationToken cancellationToken);

    Task<ApiResponse<Guid>> SaveDomainDynamicApiAsync(SaveDomainDynamicApiCommand command, CancellationToken cancellationToken);

    Task<ApiResponse> UnpublishDomainDynamicApiAsync(Guid id, CancellationToken cancellationToken);

    Task<ApiResponse> RepublishDomainDynamicApiVersionAsync(Guid versionId, CancellationToken cancellationToken);

    Task<ApiResponse<IReadOnlyList<DomainDynamicApiVersionsDto>>> GetDomainDynamicApiVersionsAsync(Guid dynamicApiId, CancellationToken cancellationToken);

    Task<ApiResponse<DomainDynamicApiVersionDto>> GetDomainDynamicApiVersionAsync(Guid id, CancellationToken cancellationToken);

    Task<ApiResponse<DynamicApiValidationResultDto>> ValidateDomainDynamicApiAsync(ValidateDomainDynamicApiCommand command, CancellationToken cancellationToken);

    Task<ApiResponse<DynamicApiTestResultDto>> TestDomainDynamicApiAsync(TestDomainDynamicApiCommand command, CancellationToken cancellationToken);

    Task<ApiResponse<DynamicApiEditorMetadataDto>> GetDynamicApiEditorMetadataAsync(Guid applicationId, Guid microserviceId, CancellationToken cancellationToken);

    Task<ApiResponse> DeleteDomainDynamicApiAsync(Guid id, CancellationToken cancellationToken);

    Task<ApiResponse<DomainDynamicApiDto>> GetDomainDynamicApiAsync(Guid id, CancellationToken cancellationToken);

    Task<ApiResponse<DomainDynamicApiDto>> GetDomainDynamicApiByCodeAsync(string code, CancellationToken cancellationToken);

    Task<PaginatedApiResponse<DomainDynamicApisDto>> GetDomainDynamicApisAsync(
        GetDomainDynamicApisQuery query,
        CancellationToken cancellationToken);

    Task<object> ExecuteAsync(
        string code,
        Guid expectedHttpType,
        Dictionary<string, object?> parameters,
        int? pageStart,
        int? pageSize,
        CancellationToken cancellationToken);

    Task<bool> IsDynamicApiMutationCompensatibleByCodeAsync(string code, CancellationToken cancellationToken);

    Task<ApiResponse<IReadOnlyList<DynamicApiSelectableTableDto>>> GetDynamicApiSelectableTablesAsync(
        Guid applicationId,
        Guid microserviceId,
        CancellationToken cancellationToken);

    Task<ApiResponse<IReadOnlyList<DomainDynamicApisByTableDto>>> GetDomainDynamicApisByTableAsync(
        string schema,
        string tableName,
        CancellationToken cancellationToken);
}
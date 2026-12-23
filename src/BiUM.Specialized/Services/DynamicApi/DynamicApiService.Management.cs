using BiUM.Contract.Enums;
using BiUM.Contract.Models.Api;
using BiUM.Core.Constants;
using BiUM.Infrastructure.Common.Models;
using BiUM.Specialized.Common.DynamicApi;
using BiUM.Specialized.Mapping;
using Microsoft.EntityFrameworkCore;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace BiUM.Specialized.Services.DynamicApi;

public partial class DynamicApiService
{
    private const int MaxMetadataTables = 100;

    public virtual async Task<ApiResponse> UnpublishDomainDynamicApiAsync(Guid id, CancellationToken cancellationToken)
    {
        var response = new ApiResponse();

        var domainDynamicApi = await DbContext.DomainDynamicApis.FirstOrDefaultAsync(x => x.Id == id, cancellationToken);

        if (domainDynamicApi is null)
        {
            await AddMessage(response, "dynamic_api_definition_not_found", cancellationToken);

            return response;
        }

        if (!CanMutateDefinition(domainDynamicApi))
        {
            await AddMessage(response, "dynamic_api_definition_access_denied", cancellationToken);

            return response;
        }

        if (!domainDynamicApi.PublishedVersion.HasValue)
        {
            await AddMessage(response, "dynamic_api_not_published", cancellationToken);

            return response;
        }

        domainDynamicApi.PublishedVersion = null;
        domainDynamicApi.Compensatible = false;

        _ = DbContext.DomainDynamicApis.Update(domainDynamicApi);

        var deactivateResponse = await DeactivateDynamicApiServicesAsync(domainDynamicApi.MicroserviceId, domainDynamicApi.Code, cancellationToken);

        if (!deactivateResponse.Success)
        {
            response.AddMessage(deactivateResponse.Messages);

            return response;
        }

        _ = await DbContext.SaveChangesAsync(cancellationToken);

        _runtimeCache.InvalidateByPrefix(BuildCacheKeyPrefix(domainDynamicApi.Id));
        await InvalidateCompensationDynamicApiCacheAsync(domainDynamicApi.Code);

        return response;
    }

    public virtual async Task<ApiResponse> RepublishDomainDynamicApiVersionAsync(Guid versionId, CancellationToken cancellationToken)
    {
        var response = new ApiResponse();

        var version = await DbContext.DomainDynamicApiVersions
            .Include(v => v.DynamicApiVersionParameters)
            .FirstOrDefaultAsync(v => v.Id == versionId, cancellationToken);

        if (version is null)
        {
            await AddMessage(response, "dynamic_api_version_not_found", cancellationToken);

            return response;
        }

        var domainDynamicApi = await DbContext.DomainDynamicApis.FirstOrDefaultAsync(x => x.Id == version.DynamicApiId, cancellationToken);

        if (domainDynamicApi is null)
        {
            await AddMessage(response, "dynamic_api_definition_not_found", cancellationToken);

            return response;
        }

        if (!CanMutateDefinition(domainDynamicApi))
        {
            await AddMessage(response, "dynamic_api_definition_access_denied", cancellationToken);

            return response;
        }

        if (version.CompiledAssembly is null)
        {
            var compile = await CompileSourceAsync(domainDynamicApi.Code, domainDynamicApi.Id, version.SourceCode, response, cancellationToken);

            if (compile is null || !compile.Result.Success)
            {
                await AddMessage(response, "dynamic_api_compile_failed", cancellationToken);

                if (compile?.Result.Error is { } error)
                {
                    response.AddMessage(new ResponseMessage
                    {
                        Code = "dynamic_api_compile_error",
                        Message = error,
                        Severity = MessageSeverity.Error
                    });
                }

                return response;
            }

            version.CompiledAssembly = compile.Result.AssemblyBytes;
            version.AssemblyHash = compile.Result.AssemblyHash;
            version.EntryPointTypeName = compile.Result.EntryPointTypeName;

            _ = DbContext.DomainDynamicApiVersions.Update(version);
        }

        domainDynamicApi.PublishedVersion = version.Version;
        domainDynamicApi.Compensatible = version.Compensatible;

        _ = DbContext.DomainDynamicApis.Update(domainDynamicApi);

        var parameters = version.DynamicApiVersionParameters
            .Select(p => new DomainDynamicApiParameter
            {
                DynamicApiId = domainDynamicApi.Id,
                DirectionType = p.DirectionType,
                Property = p.Property,
                FieldId = p.FieldId
            })
            .ToList();

        var saveServicesResponse = await SaveDynamicApiServicesAsync(
            domainDynamicApi.ApplicationId,
            domainDynamicApi.MicroserviceId,
            domainDynamicApi.Code,
            version.HttpType,
            parameters,
            cancellationToken);

        if (!saveServicesResponse.Success)
        {
            response.AddMessage(saveServicesResponse.Messages);

            return response;
        }

        _ = await DbContext.SaveChangesAsync(cancellationToken);

        _runtimeCache.InvalidateByPrefix(BuildCacheKeyPrefix(domainDynamicApi.Id));
        await InvalidateCompensationDynamicApiCacheAsync(domainDynamicApi.Code);

        return response;
    }

    public virtual async Task<ApiResponse<IReadOnlyList<DomainDynamicApiVersionsDto>>> GetDomainDynamicApiVersionsAsync(
        Guid dynamicApiId,
        CancellationToken cancellationToken)
    {
        var response = new ApiResponse<IReadOnlyList<DomainDynamicApiVersionsDto>>();

        var visible = await DbContext.DomainDynamicApis
            .AsNoTracking()
            .Where(ReadFilter())
            .AnyAsync(a => a.Id == dynamicApiId, cancellationToken);

        if (!visible)
        {
            response.Value = [];

            return response;
        }

        var versions = await DbContext.DomainDynamicApiVersions
            .AsNoTracking()
            .Where(v => v.DynamicApiId == dynamicApiId)
            .OrderByDescending(v => v.Version)
            .Select(v => new
            {
                v.Id,
                v.DynamicApiId,
                v.Version,
                v.HttpType,
                IsPublished = v.Version == v.DynamicApi.PublishedVersion,
                v.Created,
                v.CreatedTime,
                v.CreatedBy
            })
            .ToListAsync(cancellationToken);

        response.Value = versions
            .Select(v => new DomainDynamicApiVersionsDto
            {
                Id = v.Id,
                DynamicApiId = v.DynamicApiId,
                Version = v.Version,
                HttpType = v.HttpType,
                IsPublished = v.IsPublished,
                CreatedAt = AuditFieldMapping.ToLocal(v.Created, v.CreatedTime),
                CreatedBy = v.CreatedBy
            })
            .ToList();

        return response;
    }

    public virtual async Task<ApiResponse<DomainDynamicApiVersionDto>> GetDomainDynamicApiVersionAsync(
        Guid id,
        CancellationToken cancellationToken)
    {
        var response = new ApiResponse<DomainDynamicApiVersionDto>();

        var version = await DbContext.DomainDynamicApiVersions
            .AsNoTracking()
            .Where(v => v.Id == id)
            .Select(v => new
            {
                v.Id,
                v.DynamicApiId,
                v.Version,
                v.HttpType,
                v.Code,
                v.SourceCode,
                v.Created,
                v.CreatedTime,
                v.CreatedBy,
                IsPublished = v.Version == v.DynamicApi.PublishedVersion,
                Parameters = v.DynamicApiVersionParameters
                    .Select(p => new { p.DirectionType, p.Property, p.FieldId })
                    .ToList()
            })
            .FirstOrDefaultAsync(cancellationToken);

        if (version is null)
        {
            return response;
        }

        var visible = await DbContext.DomainDynamicApis
            .AsNoTracking()
            .Where(ReadFilter())
            .AnyAsync(a => a.Id == version.DynamicApiId, cancellationToken);

        if (!visible)
        {
            return response;
        }

        response.Value = new DomainDynamicApiVersionDto
        {
            Id = version.Id,
            DynamicApiId = version.DynamicApiId,
            Version = version.Version,
            HttpType = version.HttpType,
            Code = version.Code,
            SourceCode = version.SourceCode,
            IsPublished = version.IsPublished,
            CreatedAt = AuditFieldMapping.ToLocal(version.Created, version.CreatedTime),
            CreatedBy = version.CreatedBy,
            Parameters = version.Parameters
                .Select(p => new DomainDynamicApiVersionParameterDto
                {
                    DirectionType = p.DirectionType,
                    Property = p.Property,
                    FieldId = p.FieldId
                })
                .ToList()
        };

        return response;
    }

    public virtual async Task<ApiResponse<DynamicApiEditorMetadataDto>> GetDynamicApiEditorMetadataAsync(
        Guid applicationId,
        Guid microserviceId,
        CancellationToken cancellationToken)
    {
        var response = new ApiResponse<DynamicApiEditorMetadataDto>();
        var tables = new List<DynamicApiEditorTableDto>();

        if (applicationId != Guid.Empty && microserviceId != Guid.Empty)
        {
            var selectable = await GetDynamicApiSelectableTablesAsync(applicationId, microserviceId, cancellationToken);
            var introspector = await CreateIntrospectorAsync(cancellationToken);

            foreach (var table in (selectable.Value ?? []).Take(MaxMetadataTables))
            {
                var columns = introspector is null
                    ? []
                    : await introspector.GetColumnsAsync(table.Schema, table.TableName, cancellationToken);

                tables.Add(new DynamicApiEditorTableDto
                {
                    Schema = table.Schema,
                    TableName = table.TableName,
                    Columns = columns
                        .Select(c => new DynamicApiEditorPropertyDto { Name = DynamicApiEntityCodegen.ToPropertyName(c.ColumnName), Type = c.ClrTypeName })
                        .ToList()
                });
            }
        }

        response.Value = new DynamicApiEditorMetadataDto
        {
            Context = DynamicApiEditorMetadataCatalog.Context,
            DbSets = DynamicApiEditorMetadataCatalog.GetDbSets(DbContext),
            Tables = tables
        };

        return response;
    }

    protected virtual async Task<ApiResponse> DeactivateDynamicApiServicesAsync(
        Guid microserviceId,
        string code,
        CancellationToken cancellationToken)
    {
        var response = new ApiResponse();

        var payload = new Dictionary<string, dynamic>
        {
            { "MicroserviceId", microserviceId },
            { "Code", code }
        };

        var responseApi = await _httpClientsService.CallService<ApiResponse>(
            serviceId: Ids.Service.DeactivateDynamicApiServices.Id,
            parameters: payload,
            cancellationToken: cancellationToken);

        if (!responseApi.Success)
        {
            response.AddMessage(responseApi.Messages);
        }

        return response;
    }
}
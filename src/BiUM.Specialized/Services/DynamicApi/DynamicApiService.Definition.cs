using BiUM.Contract.Models.Api;
using BiUM.Core.Common.Utils;
using BiUM.Core.Constants;
using BiUM.Infrastructure.Common.Models;
using BiUM.Specialized.Common.DynamicApi;
using BiUM.Specialized.Common.Models;
using BiUM.Specialized.Database;
using BiUM.Specialized.Mapping;
using Microsoft.EntityFrameworkCore;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Linq.Expressions;
using System.Threading;
using System.Threading.Tasks;

namespace BiUM.Specialized.Services.DynamicApi;

public partial class DynamicApiService
{
    public virtual async Task<ApiResponse<Guid>> SaveDomainDynamicApiAsync(
        SaveDomainDynamicApiCommand command,
        CancellationToken cancellationToken)
    {
        var response = new ApiResponse<Guid>();

        if (command.ApplicationId == Guid.Empty)
        {
            await AddMessage(response, "dynamic_api_application_is_required", cancellationToken);

            return response;
        }

        if (command.MicroserviceId == Guid.Empty)
        {
            await AddMessage(response, "dynamic_api_microservice_is_required", cancellationToken);

            return response;
        }

        if (string.IsNullOrWhiteSpace(command.Code))
        {
            await AddMessage(response, "dynamic_api_code_is_required", cancellationToken);

            return response;
        }

        var domainDynamicApi = await DbContext.DomainDynamicApis
            .Include(x => x.DynamicApiParameters)
            .FirstOrDefaultAsync(x => x.Id == command.Id, cancellationToken);

        var code = command.Code.Trim();
        var currentId = domainDynamicApi?.Id ?? command.Id ?? Guid.Empty;
        var codeInUse = await DbContext.DomainDynamicApis
            .AsNoTracking()
            .AnyAsync(x => x.Code == code && x.Id != currentId, cancellationToken);

        if (codeInUse)
        {
            await AddMessage(response, "dynamic_api_code_already_exists", cancellationToken);

            return response;
        }

        var requestTenantId = ResolveRequestTenantId(command.TenantId);

        if (domainDynamicApi is null)
        {
            if (!CanCreateDefinition())
            {
                await AddMessage(response, "dynamic_api_definition_access_denied", cancellationToken);

                return response;
            }

            domainDynamicApi = new DomainDynamicApi
            {
                Id = command.Id ?? GuidGenerator.New(),
                ApplicationId = command.ApplicationId,
                TenantId = requestTenantId,
                MicroserviceId = command.MicroserviceId,
                Name = command.NameTr!.ToTranslationString(),
                Code = code,
                Description = command.Description,
                HttpType = command.HttpType,
                ExecutionType = command.ExecutionType,
                RuntimePlatformType = command.RuntimePlatformType,
                SourceCode = command.SourceCode,
                Compensatible = false,
                CompileStatusType = Ids.Parameter.DynamicApiCompileStatus.Values.Draft,
                Active = true
            };

            _ = DbContext.DomainDynamicApis.Add(domainDynamicApi);

            foreach (var param in command.DynamicApiParameters.Where(p => p._rowStatus != RowStatuses.Deleted))
            {
                DbContext.DomainDynamicApiParameters.Add(new DomainDynamicApiParameter
                {
                    DynamicApiId = domainDynamicApi.Id,
                    DirectionType = param.DirectionType,
                    Property = param.Property,
                    FieldId = param.FieldId
                });
            }
        }
        else
        {
            if (!CanMutateDefinition(domainDynamicApi))
            {
                await AddMessage(response, "dynamic_api_definition_access_denied", cancellationToken);

                return response;
            }

            var sourceChanged = !string.Equals(domainDynamicApi.SourceCode, command.SourceCode, StringComparison.Ordinal);

            domainDynamicApi.Name = command.NameTr!.ToTranslationString();
            domainDynamicApi.Code = code;
            domainDynamicApi.Description = command.Description;
            domainDynamicApi.HttpType = command.HttpType;
            domainDynamicApi.ExecutionType = command.ExecutionType;
            domainDynamicApi.RuntimePlatformType = command.RuntimePlatformType;
            domainDynamicApi.SourceCode = command.SourceCode;
            domainDynamicApi.Active = command.Active ?? domainDynamicApi.Active;

            if (sourceChanged)
            {
                domainDynamicApi.CompileStatusType = Ids.Parameter.DynamicApiCompileStatus.Values.Draft;
                domainDynamicApi.CompileError = null;
            }

            if (domainDynamicApi.TenantId == Guid.Empty && requestTenantId != Guid.Empty)
            {
                domainDynamicApi.TenantId = requestTenantId;
            }

            var paramIds = command.DynamicApiParameters
                .Where(p => p._rowStatus is RowStatuses.Edited or RowStatuses.Deleted)
                .Select(p => p.Id)
                .Distinct()
                .ToList();

            var prefetched = paramIds.Count > 0
                ? await DbContext.DomainDynamicApiParameters
                    .Where(p => paramIds.Contains(p.Id))
                    .ToDictionaryAsync(p => p.Id, cancellationToken)
                : [];

            foreach (var param in command.DynamicApiParameters)
            {
                switch (param._rowStatus)
                {
                    case RowStatuses.New:
                        DbContext.DomainDynamicApiParameters.Add(new DomainDynamicApiParameter
                        {
                            DynamicApiId = domainDynamicApi.Id,
                            DirectionType = param.DirectionType,
                            Property = param.Property,
                            FieldId = param.FieldId
                        });
                        break;
                    case RowStatuses.Edited when prefetched.TryGetValue(param.Id, out var existing):
                        existing.DirectionType = param.DirectionType;
                        existing.Property = param.Property;
                        existing.FieldId = param.FieldId;
                        _ = DbContext.DomainDynamicApiParameters.Update(existing);
                        break;
                    case RowStatuses.Deleted when prefetched.TryGetValue(param.Id, out var toDelete):
                        _ = DbContext.DomainDynamicApiParameters.Remove(toDelete);
                        break;
                }
            }

            _ = DbContext.DomainDynamicApis.Update(domainDynamicApi);
        }

        await SaveTranslations(
            DbContext.DomainDynamicApiTranslations,
            domainDynamicApi.Id,
            nameof(domainDynamicApi.Name),
            command.NameTr ?? [],
            cancellationToken);

        if (!await ValidateAndSyncTableReferencesAsync(
                domainDynamicApi,
                command.ApplicationId,
                command.MicroserviceId,
                command.SourceCode,
                requirePhysicalTable: false,
                response,
                cancellationToken))
        {
            return response;
        }

        _ = await DbContext.SaveChangesAsync(cancellationToken);

        await InvalidateCompensationDynamicApiCacheAsync(code);

        response.Value = domainDynamicApi.Id;

        return response;
    }

    public virtual async Task<ApiResponse> DeleteDomainDynamicApiAsync(Guid id, CancellationToken cancellationToken)
    {
        var response = new ApiResponse();

        var domainDynamicApi = await DbContext.DomainDynamicApis
            .Include(x => x.DynamicApiParameters)
            .FirstOrDefaultAsync(x => x.Id == id, cancellationToken);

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

        if (domainDynamicApi.PublishedVersion.HasValue)
        {
            await AddMessage(response, "dynamic_api_definition_can_not_delete_that_published", cancellationToken);

            return response;
        }

        foreach (var param in domainDynamicApi.DynamicApiParameters.ToList())
        {
            _ = DbContext.DomainDynamicApiParameters.Remove(param);
        }

        foreach (var table in await DbContext.DomainDynamicApiTables.Where(t => t.DynamicApiId == id).ToListAsync(cancellationToken))
        {
            _ = DbContext.DomainDynamicApiTables.Remove(table);
        }

        _ = DbContext.DomainDynamicApis.Remove(domainDynamicApi);
        _ = await DbContext.SaveChangesAsync(cancellationToken);

        return response;
    }

    public virtual async Task<ApiResponse<DomainDynamicApiDto>> GetDomainDynamicApiAsync(
        Guid id,
        CancellationToken cancellationToken)
    {
        var returnObject = new ApiResponse<DomainDynamicApiDto>();

        var domainDynamicApi = await DbContext.DomainDynamicApis
            .Where(ReadFilter())
            .FirstOrDefaultAsync<DomainDynamicApi, DomainDynamicApiDto>(x => x.Id == id, Mapper, cancellationToken);

        if (domainDynamicApi is not null)
        {
            var unpublished = await GetUnpublishedChangeIdsAsync([domainDynamicApi.Id], cancellationToken);
            domainDynamicApi.HasUnpublishedChanges = unpublished.Contains(domainDynamicApi.Id);
        }

        returnObject.Value = domainDynamicApi;

        return returnObject;
    }

    public virtual async Task<ApiResponse<DomainDynamicApiDto>> GetDomainDynamicApiByCodeAsync(
        string code,
        CancellationToken cancellationToken)
    {
        var returnObject = new ApiResponse<DomainDynamicApiDto>();

        var domainDynamicApi = await DbContext.DomainDynamicApis
            .Where(ReadFilter())
            .FirstOrDefaultAsync<DomainDynamicApi, DomainDynamicApiDto>(x => x.Code == code, Mapper, cancellationToken);

        if (domainDynamicApi is not null)
        {
            var unpublished = await GetUnpublishedChangeIdsAsync([domainDynamicApi.Id], cancellationToken);
            domainDynamicApi.HasUnpublishedChanges = unpublished.Contains(domainDynamicApi.Id);
        }

        returnObject.Value = domainDynamicApi;

        return returnObject;
    }

    public virtual async Task<PaginatedApiResponse<DomainDynamicApisDto>> GetDomainDynamicApisAsync(
        GetDomainDynamicApisQuery query,
        CancellationToken cancellationToken)
    {
        var applicationId = query.ApplicationId;
        var microserviceId = query.MicroserviceId;
        var httpType = query.HttpType;
        var active = query.Active;
        var name = query.Name;
        var code = query.Code;
        var q = query.Q;

        var response = await DbContext.DomainDynamicApis
            .Where(ReadFilter())
            .WhereExpanded(api =>
                (!applicationId.HasValue || api.ApplicationId == applicationId.Value) &&
                (!microserviceId.HasValue || api.MicroserviceId == microserviceId.Value) &&
                (!httpType.HasValue || api.HttpType == httpType.Value) &&
                (!active.HasValue || api.Active == active.Value) &&
                api.ApplyAnyContains(x => x.DomainDynamicApiTranslations, rt => rt.Translation, q, childFilter: rt => rt.LanguageId == CorrelationContext.LanguageId) &&
                api.ApplyContains(x => x.Name, name) &&
                api.ApplyContains(x => x.Code, code))
            .ToPaginatedListAsync<DomainDynamicApi, DomainDynamicApisDto>(
                PaginationQuery.ToPageBaseQuery(query.PageStart, query.PageSize),
                Mapper,
                cancellationToken);

        if (response.Value is { Count: > 0 } items)
        {
            var unpublished = await GetUnpublishedChangeIdsAsync(items.Select(x => x.Id).ToList(), cancellationToken);

            foreach (var item in items)
            {
                item.HasUnpublishedChanges = unpublished.Contains(item.Id);
            }
        }

        return response;
    }

    private async Task<HashSet<Guid>> GetUnpublishedChangeIdsAsync(IReadOnlyCollection<Guid> ids, CancellationToken cancellationToken)
    {
        var rows = await DbContext.DomainDynamicApis
            .AsNoTracking()
            .Where(a => ids.Contains(a.Id))
            .Select(a => new
            {
                a.Id,
                a.PublishedVersion,
                Changed = a.DynamicApiVersions
                    .Where(v => v.Version == a.PublishedVersion)
                    .Select(v => v.SourceCode != a.SourceCode || v.HttpType != a.HttpType)
                    .FirstOrDefault()
            })
            .ToListAsync(cancellationToken);

        return rows
            .Where(r => r.PublishedVersion is null || r.Changed)
            .Select(r => r.Id)
            .ToHashSet();
    }

    private static readonly TimeSpan _dynamicApiCompensationCacheL2Ttl = TimeSpan.FromDays(1);
    private static readonly TimeSpan _dynamicApiCompensationCacheL1Ttl = TimeSpan.FromMinutes(5);

    public async Task<bool> IsDynamicApiMutationCompensatibleByCodeAsync(string code, CancellationToken cancellationToken)
    {
        var cacheKey = $"bium:compensation:dynamicapi:{BiAppOptions.Domain}:{code}";

        if (_inMemoryClient is not null)
        {
            try
            {
                var l1 = await _inMemoryClient.GetAsync<bool?>(cacheKey);

                if (l1.Value is not null)
                {
                    return l1.Value.Value;
                }
            }
            catch { }
        }

        if (_redisClient is not null)
        {
            try
            {
                var l2 = await _redisClient.GetAsync<bool?>(cacheKey);

                if (l2.Value is not null)
                {
                    if (_inMemoryClient is not null)
                    {
                        try { await _inMemoryClient.AddAsync<bool?>(cacheKey, l2.Value, _dynamicApiCompensationCacheL1Ttl); } catch { }
                    }

                    return l2.Value.Value;
                }
            }
            catch { }
        }

        try
        {
            var definition = await DbContext.DomainDynamicApis
                .AsNoTracking()
                .FirstOrDefaultAsync(x => x.Code == code, cancellationToken);

            var result = definition?.Compensatible == true;

            if (_redisClient is not null)
            {
                try { await _redisClient.AddAsync<bool?>(cacheKey, result, _dynamicApiCompensationCacheL2Ttl); } catch { }
            }

            if (_inMemoryClient is not null)
            {
                try { await _inMemoryClient.AddAsync<bool?>(cacheKey, result, _dynamicApiCompensationCacheL1Ttl); } catch { }
            }

            return result;
        }
        catch
        {
            return false;
        }
    }

    private async Task InvalidateCompensationDynamicApiCacheAsync(string code)
    {
        var cacheKey = $"bium:compensation:dynamicapi:{BiAppOptions.Domain}:{code}";

        if (_redisClient is not null)
        {
            try { await _redisClient.RemoveAsync(cacheKey); } catch { }
        }

        if (_inMemoryClient is not null)
        {
            try { await _inMemoryClient.RemoveAsync(cacheKey); } catch { }
        }
    }

    private Expression<Func<DomainDynamicApi, bool>> ReadFilter()
    {
        var ctxTenant = CorrelationContext.TenantId;

        return api =>
            api.TenantId == Ids.Customer.System.Id ||
            ctxTenant == null ||
            (ctxTenant.HasValue && api.TenantId == ctxTenant.Value);
    }

    private Guid ResolveRequestTenantId(Guid bodyTenantId)
    {
        var headerTenantId = CorrelationContext.TenantId;

        if ((headerTenantId is null || IsSystemTenantContext(headerTenantId)) && bodyTenantId != Guid.Empty)
        {
            return bodyTenantId;
        }

        return headerTenantId ?? Guid.Empty;
    }

    private static bool IsSystemTenantContext(Guid? ctxTenant) =>
        ctxTenant.HasValue && ctxTenant.Value == Ids.Customer.System.Id;

    private bool CanMutateDefinition(DomainDynamicApi api)
    {
        var ctx = CorrelationContext.TenantId;

        if (IsSystemTenantContext(ctx) || ctx is null)
        {
            return true;
        }

        return ctx.HasValue && api.TenantId == ctx.Value;
    }

    private bool CanCreateDefinition()
    {
        var ctx = CorrelationContext.TenantId;

        if (IsSystemTenantContext(ctx) || ctx is null)
        {
            return true;
        }

        return ctx.HasValue && ctx.Value != Guid.Empty;
    }
}
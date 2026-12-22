using BiUM.Bolt.Database;
using BiUM.Contract.Models.Api;
using BiUM.Core.Common.Configs;
using BiUM.Core.Constants;
using BiUM.Infrastructure.Common.Models;
using BiUM.Specialized.Common;
using BiUM.Specialized.Database;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace BiUM.Bolt.Services;

public interface IBoltBaseTablesService
{
    Task<IReadOnlyList<Guid>> GetDomainTranslationIdsAsync(CancellationToken cancellationToken);

    Task<IReadOnlyList<Guid>> GetDomainCrudIdsAsync(CancellationToken cancellationToken);

    Task<IReadOnlyList<Guid>> GetDomainDynamicApiIdsAsync(CancellationToken cancellationToken);

    Task<ApiResponse> UpdateBoltDomainTranslation(Guid id, CancellationToken cancellationToken);

    Task<ApiResponse> UpdateBoltDomainTranslations(IReadOnlyList<Guid> ids, CancellationToken cancellationToken);

    Task<ApiResponse> UpdateBoltDomainCrud(Guid id, CancellationToken cancellationToken);

    Task<ApiResponse> UpdateBoltDomainDynamicApi(Guid id, CancellationToken cancellationToken);
}

public sealed class BoltBaseTablesService : SpecializedBase, IBoltBaseTablesService
{
    private readonly IDbContext _context;
    private readonly IBaseBoltDbContext _boltContext;
    private readonly BoltOptions _boltOptions;

    public BoltBaseTablesService(IServiceProvider serviceProvider) : base(serviceProvider)
    {
        _context = serviceProvider.GetRequiredService<IDbContext>();
        _boltContext = serviceProvider.GetRequiredService<IBaseBoltDbContext>();
        _boltOptions = serviceProvider.GetRequiredService<IOptions<BoltOptions>>().Value;
    }

    public async Task<IReadOnlyList<Guid>> GetDomainTranslationIdsAsync(CancellationToken cancellationToken)
    {
        return await _context.DomainTranslations.AsNoTracking().OrderBy(x => x.Id).Select(x => x.Id).ToListAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<Guid>> GetDomainCrudIdsAsync(CancellationToken cancellationToken)
    {
        return await _context.DomainCruds.AsNoTracking().Where(x => x.TenantId == Ids.Customer.System.Id).OrderBy(x => x.Id).Select(x => x.Id).ToListAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<Guid>> GetDomainDynamicApiIdsAsync(CancellationToken cancellationToken)
    {
        return await _context.DomainDynamicApis.AsNoTracking().Where(x => x.TenantId == Ids.Customer.System.Id).OrderBy(x => x.Id).Select(x => x.Id).ToListAsync(cancellationToken);
    }

    public async Task<ApiResponse> UpdateBoltDomainTranslation(Guid id, CancellationToken cancellationToken)
    {
        var response = new ApiResponse();

        if (!await IsSystemAsync(response, cancellationToken))
        {
            return response;
        }

        var translation = await _context.DomainTranslations.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id, cancellationToken);

        if (translation is null)
        {
            return response;
        }

        var details = await _context.DomainTranslationDetails.AsNoTracking().Where(x => x.TranslationId == id).ToListAsync(cancellationToken);
        var detailIds = details.Select(x => x.Id).ToList();

        var deleteDetailIds = await _boltContext.DomainTranslationDetails.IgnoreQueryFilters().AsNoTracking()
            .Where(x => x.TranslationId == id && !detailIds.Contains(x.Id))
            .Select(x => x.Id)
            .ToListAsync(cancellationToken);

        await _boltContext.AddOrUpdate(1, nameof(IDbContext.DomainTranslations), translation, cancellationToken);
        await _boltContext.AddOrUpdate(2, nameof(IDbContext.DomainTranslationDetails), details, cancellationToken);
        await _boltContext.Delete(3, nameof(IDbContext.DomainTranslationDetails), deleteDetailIds, cancellationToken);

        await _boltContext.SaveChangesAsync(cancellationToken);

        return response;
    }

    public async Task<ApiResponse> UpdateBoltDomainTranslations(IReadOnlyList<Guid> ids, CancellationToken cancellationToken)
    {
        var response = new ApiResponse();

        if (!await IsSystemAsync(response, cancellationToken))
        {
            return response;
        }

        var translations = new List<DomainTranslation>(ids.Count);
        var details = new List<DomainTranslationDetail>();
        var deleteDetailIds = new List<Guid>();

        foreach (var chunk in ids.Distinct().Chunk(Database.Extensions.ExistingRowsQueryChunkSize))
        {
            var chunkTranslations = await _context.DomainTranslations.AsNoTracking().Where(x => chunk.Contains(x.Id)).ToListAsync(cancellationToken);
            var translationIds = chunkTranslations.Select(x => x.Id).ToList();

            var chunkDetails = await _context.DomainTranslationDetails.AsNoTracking().Where(x => translationIds.Contains(x.TranslationId)).ToListAsync(cancellationToken);
            var detailIds = chunkDetails.Select(x => x.Id).ToHashSet();

            var boltDetailIds = await _boltContext.DomainTranslationDetails.IgnoreQueryFilters().AsNoTracking()
                .Where(x => translationIds.Contains(x.TranslationId))
                .Select(x => x.Id)
                .ToListAsync(cancellationToken);

            translations.AddRange(chunkTranslations);
            details.AddRange(chunkDetails);
            deleteDetailIds.AddRange(boltDetailIds.Where(x => !detailIds.Contains(x)));
        }

        if (translations.Count == 0)
        {
            return response;
        }

        await _boltContext.AddOrUpdate(1, nameof(IDbContext.DomainTranslations), translations, cancellationToken);
        await _boltContext.AddOrUpdate(2, nameof(IDbContext.DomainTranslationDetails), details, cancellationToken);
        await _boltContext.Delete(3, nameof(IDbContext.DomainTranslationDetails), deleteDetailIds, cancellationToken);

        await _boltContext.SaveChangesAsync(cancellationToken);

        return response;
    }

    public async Task<ApiResponse> UpdateBoltDomainCrud(Guid id, CancellationToken cancellationToken)
    {
        var response = new ApiResponse();

        if (!await IsSystemAsync(response, cancellationToken))
        {
            return response;
        }

        var crud = await _context.DomainCruds.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id, cancellationToken);

        if (crud is null)
        {
            return response;
        }

        if (crud.TenantId != Ids.Customer.System.Id)
        {
            await AddMessage(response, BoltEntityService.SystemRecordRequiredMessageCode, cancellationToken);

            return response;
        }

        var columns = await _context.DomainCrudColumns.AsNoTracking().Where(x => x.CrudId == id).ToListAsync(cancellationToken);
        var columnIds = columns.Select(x => x.Id).ToList();
        var boltColumnIds = await _boltContext.DomainCrudColumns.IgnoreQueryFilters().AsNoTracking().Where(x => x.CrudId == id).Select(x => x.Id).ToListAsync(cancellationToken);

        var partialUpdates = await _context.DomainCrudPartialUpdates.AsNoTracking().Where(x => x.CrudId == id).ToListAsync(cancellationToken);
        var partialUpdateIds = partialUpdates.Select(x => x.Id).ToList();
        var boltPartialUpdateIds = await _boltContext.DomainCrudPartialUpdates.IgnoreQueryFilters().AsNoTracking().Where(x => x.CrudId == id).Select(x => x.Id).ToListAsync(cancellationToken);
        var allPartialUpdateIds = partialUpdateIds.Union(boltPartialUpdateIds).ToList();

        var partialUpdateColumns = await _context.DomainCrudPartialUpdateColumns.AsNoTracking().Where(x => partialUpdateIds.Contains(x.PartialUpdateId)).ToListAsync(cancellationToken);
        var partialUpdateColumnIds = partialUpdateColumns.Select(x => x.Id).ToList();

        var translationRecordIds = columnIds.Union(partialUpdateIds).Append(id).ToList();
        var translations = await _context.DomainCrudTranslations.AsNoTracking().Where(x => translationRecordIds.Contains(x.RecordId)).ToListAsync(cancellationToken);
        var translationIds = translations.Select(x => x.Id).ToList();
        var allTranslationRecordIds = translationRecordIds.Union(boltColumnIds).Union(boltPartialUpdateIds).ToList();

        var versions = await _context.DomainCrudVersions.AsNoTracking().Where(x => x.CrudId == id).ToListAsync(cancellationToken);
        var versionIds = versions.Select(x => x.Id).ToList();
        var boltVersionIds = await _boltContext.DomainCrudVersions.IgnoreQueryFilters().AsNoTracking().Where(x => x.CrudId == id).Select(x => x.Id).ToListAsync(cancellationToken);
        var allVersionIds = versionIds.Union(boltVersionIds).ToList();

        var versionColumns = await _context.DomainCrudVersionColumns.AsNoTracking().Where(x => versionIds.Contains(x.CrudVersionId)).ToListAsync(cancellationToken);
        var versionColumnIds = versionColumns.Select(x => x.Id).ToList();

        var versionPartialUpdates = await _context.DomainCrudVersionPartialUpdates.AsNoTracking().Where(x => versionIds.Contains(x.CrudVersionId)).ToListAsync(cancellationToken);
        var versionPartialUpdateIds = versionPartialUpdates.Select(x => x.Id).ToList();
        var boltVersionPartialUpdateIds = await _boltContext.DomainCrudVersionPartialUpdates.IgnoreQueryFilters().AsNoTracking().Where(x => allVersionIds.Contains(x.CrudVersionId)).Select(x => x.Id).ToListAsync(cancellationToken);
        var allVersionPartialUpdateIds = versionPartialUpdateIds.Union(boltVersionPartialUpdateIds).ToList();

        var versionPartialUpdateColumns = await _context.DomainCrudVersionPartialUpdateColumns.AsNoTracking().Where(x => versionPartialUpdateIds.Contains(x.VersionPartialUpdateId)).ToListAsync(cancellationToken);
        var versionPartialUpdateColumnIds = versionPartialUpdateColumns.Select(x => x.Id).ToList();

        var deleteVersionPartialUpdateColumnIds = await _boltContext.DomainCrudVersionPartialUpdateColumns.IgnoreQueryFilters().AsNoTracking()
            .Where(x => allVersionPartialUpdateIds.Contains(x.VersionPartialUpdateId) && !versionPartialUpdateColumnIds.Contains(x.Id))
            .Select(x => x.Id)
            .ToListAsync(cancellationToken);

        var deleteVersionPartialUpdateIds = boltVersionPartialUpdateIds.Except(versionPartialUpdateIds).ToList();

        var deleteVersionColumnIds = await _boltContext.DomainCrudVersionColumns.IgnoreQueryFilters().AsNoTracking()
            .Where(x => allVersionIds.Contains(x.CrudVersionId) && !versionColumnIds.Contains(x.Id))
            .Select(x => x.Id)
            .ToListAsync(cancellationToken);

        var deleteVersionIds = boltVersionIds.Except(versionIds).ToList();

        var deleteTranslationIds = await _boltContext.DomainCrudTranslations.IgnoreQueryFilters().AsNoTracking()
            .Where(x => allTranslationRecordIds.Contains(x.RecordId) && !translationIds.Contains(x.Id))
            .Select(x => x.Id)
            .ToListAsync(cancellationToken);

        var deletePartialUpdateColumnIds = await _boltContext.DomainCrudPartialUpdateColumns.IgnoreQueryFilters().AsNoTracking()
            .Where(x => allPartialUpdateIds.Contains(x.PartialUpdateId) && !partialUpdateColumnIds.Contains(x.Id))
            .Select(x => x.Id)
            .ToListAsync(cancellationToken);

        var deletePartialUpdateIds = boltPartialUpdateIds.Except(partialUpdateIds).ToList();
        var deleteColumnIds = boltColumnIds.Except(columnIds).ToList();

        await _boltContext.AddOrUpdate(1, nameof(IDbContext.DomainCruds), crud, cancellationToken);
        await _boltContext.AddOrUpdate(2, nameof(IDbContext.DomainCrudColumns), columns, cancellationToken);
        await _boltContext.AddOrUpdate(3, nameof(IDbContext.DomainCrudPartialUpdates), partialUpdates, cancellationToken);
        await _boltContext.AddOrUpdate(4, nameof(IDbContext.DomainCrudPartialUpdateColumns), partialUpdateColumns, cancellationToken);
        await _boltContext.AddOrUpdate(5, nameof(IDbContext.DomainCrudTranslations), translations, cancellationToken);
        await _boltContext.AddOrUpdate(6, nameof(IDbContext.DomainCrudVersions), versions, cancellationToken);
        await _boltContext.AddOrUpdate(7, nameof(IDbContext.DomainCrudVersionColumns), versionColumns, cancellationToken);
        await _boltContext.AddOrUpdate(8, nameof(IDbContext.DomainCrudVersionPartialUpdates), versionPartialUpdates, cancellationToken);
        await _boltContext.AddOrUpdate(9, nameof(IDbContext.DomainCrudVersionPartialUpdateColumns), versionPartialUpdateColumns, cancellationToken);

        await _boltContext.Delete(10, nameof(IDbContext.DomainCrudVersionPartialUpdateColumns), deleteVersionPartialUpdateColumnIds, cancellationToken);
        await _boltContext.Delete(11, nameof(IDbContext.DomainCrudVersionPartialUpdates), deleteVersionPartialUpdateIds, cancellationToken);
        await _boltContext.Delete(12, nameof(IDbContext.DomainCrudVersionColumns), deleteVersionColumnIds, cancellationToken);
        await _boltContext.Delete(13, nameof(IDbContext.DomainCrudVersions), deleteVersionIds, cancellationToken);
        await _boltContext.Delete(14, nameof(IDbContext.DomainCrudTranslations), deleteTranslationIds, cancellationToken);
        await _boltContext.Delete(15, nameof(IDbContext.DomainCrudPartialUpdateColumns), deletePartialUpdateColumnIds, cancellationToken);
        await _boltContext.Delete(16, nameof(IDbContext.DomainCrudPartialUpdates), deletePartialUpdateIds, cancellationToken);
        await _boltContext.Delete(17, nameof(IDbContext.DomainCrudColumns), deleteColumnIds, cancellationToken);

        await _boltContext.SaveChangesAsync(cancellationToken);

        return response;
    }

    public async Task<ApiResponse> UpdateBoltDomainDynamicApi(Guid id, CancellationToken cancellationToken)
    {
        var response = new ApiResponse();

        if (!await IsSystemAsync(response, cancellationToken))
        {
            return response;
        }

        var dynamicApi = await _context.DomainDynamicApis.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id, cancellationToken);

        if (dynamicApi is null)
        {
            return response;
        }

        if (dynamicApi.TenantId != Ids.Customer.System.Id)
        {
            await AddMessage(response, BoltEntityService.SystemRecordRequiredMessageCode, cancellationToken);

            return response;
        }

        var parameters = await _context.DomainDynamicApiParameters.AsNoTracking().Where(x => x.DynamicApiId == id).ToListAsync(cancellationToken);
        var parameterIds = parameters.Select(x => x.Id).ToList();
        var boltParameterIds = await _boltContext.DomainDynamicApiParameters.IgnoreQueryFilters().AsNoTracking().Where(x => x.DynamicApiId == id).Select(x => x.Id).ToListAsync(cancellationToken);

        var tables = await _context.DomainDynamicApiTables.AsNoTracking().Where(x => x.DynamicApiId == id).ToListAsync(cancellationToken);
        var tableIds = tables.Select(x => x.Id).ToList();
        var boltTableIds = await _boltContext.DomainDynamicApiTables.IgnoreQueryFilters().AsNoTracking().Where(x => x.DynamicApiId == id).Select(x => x.Id).ToListAsync(cancellationToken);

        var translationRecordIds = parameterIds.Append(id).ToList();
        var translations = await _context.DomainDynamicApiTranslations.AsNoTracking().Where(x => translationRecordIds.Contains(x.RecordId)).ToListAsync(cancellationToken);
        var translationIds = translations.Select(x => x.Id).ToList();
        var allTranslationRecordIds = translationRecordIds.Union(boltParameterIds).ToList();

        var versions = await _context.DomainDynamicApiVersions.AsNoTracking().Where(x => x.DynamicApiId == id).ToListAsync(cancellationToken);
        var versionIds = versions.Select(x => x.Id).ToList();
        var boltVersionIds = await _boltContext.DomainDynamicApiVersions.IgnoreQueryFilters().AsNoTracking().Where(x => x.DynamicApiId == id).Select(x => x.Id).ToListAsync(cancellationToken);
        var allVersionIds = versionIds.Union(boltVersionIds).ToList();

        var versionParameters = await _context.DomainDynamicApiVersionParameters.AsNoTracking().Where(x => versionIds.Contains(x.DynamicApiVersionId)).ToListAsync(cancellationToken);
        var versionParameterIds = versionParameters.Select(x => x.Id).ToList();

        var deleteVersionParameterIds = await _boltContext.DomainDynamicApiVersionParameters.IgnoreQueryFilters().AsNoTracking()
            .Where(x => allVersionIds.Contains(x.DynamicApiVersionId) && !versionParameterIds.Contains(x.Id))
            .Select(x => x.Id)
            .ToListAsync(cancellationToken);

        var deleteTranslationIds = await _boltContext.DomainDynamicApiTranslations.IgnoreQueryFilters().AsNoTracking()
            .Where(x => allTranslationRecordIds.Contains(x.RecordId) && !translationIds.Contains(x.Id))
            .Select(x => x.Id)
            .ToListAsync(cancellationToken);

        await _boltContext.AddOrUpdate(1, nameof(IDbContext.DomainDynamicApis), dynamicApi, cancellationToken);
        await _boltContext.AddOrUpdate(2, nameof(IDbContext.DomainDynamicApiParameters), parameters, cancellationToken);
        await _boltContext.AddOrUpdate(3, nameof(IDbContext.DomainDynamicApiTables), tables, cancellationToken);
        await _boltContext.AddOrUpdate(4, nameof(IDbContext.DomainDynamicApiTranslations), translations, cancellationToken);
        await _boltContext.AddOrUpdate(5, nameof(IDbContext.DomainDynamicApiVersions), versions, cancellationToken);
        await _boltContext.AddOrUpdate(6, nameof(IDbContext.DomainDynamicApiVersionParameters), versionParameters, cancellationToken);

        await _boltContext.Delete(7, nameof(IDbContext.DomainDynamicApiVersionParameters), deleteVersionParameterIds, cancellationToken);
        await _boltContext.Delete(8, nameof(IDbContext.DomainDynamicApiVersions), boltVersionIds.Except(versionIds).ToList(), cancellationToken);
        await _boltContext.Delete(9, nameof(IDbContext.DomainDynamicApiTranslations), deleteTranslationIds, cancellationToken);
        await _boltContext.Delete(10, nameof(IDbContext.DomainDynamicApiTables), boltTableIds.Except(tableIds).ToList(), cancellationToken);
        await _boltContext.Delete(11, nameof(IDbContext.DomainDynamicApiParameters), boltParameterIds.Except(parameterIds).ToList(), cancellationToken);

        await _boltContext.SaveChangesAsync(cancellationToken);

        return response;
    }

    private async Task<bool> IsSystemAsync(ApiResponse response, CancellationToken cancellationToken)
    {
        var deniedMessageCode = _boltOptions.GetWriteDeniedMessageCode(CorrelationContext.TenantId, CorrelationContext.ApplicationId);

        if (deniedMessageCode is null)
        {
            return true;
        }

        await AddMessage(response, deniedMessageCode, cancellationToken);

        return false;
    }
}

public sealed class DomainTranslationBoltPushSource : IBoltPushSource
{
    private readonly IBoltBaseTablesService _service;

    public DomainTranslationBoltPushSource(IBoltBaseTablesService service)
    {
        _service = service;
    }

    public string Name => "DomainTranslations";

    public int Order => 1000;

    public int BatchSize => IBoltPushSource.DefaultBatchSize;

    public Task<IReadOnlyList<Guid>> GetIdsAsync(CancellationToken cancellationToken) => _service.GetDomainTranslationIdsAsync(cancellationToken);

    public Task<ApiResponse> PushAsync(Guid id, CancellationToken cancellationToken) => _service.UpdateBoltDomainTranslation(id, cancellationToken);

    public Task<ApiResponse> PushBatchAsync(IReadOnlyList<Guid> ids, CancellationToken cancellationToken) => _service.UpdateBoltDomainTranslations(ids, cancellationToken);
}

public sealed class DomainCrudBoltPushSource : IBoltPushSource
{
    private readonly IBoltBaseTablesService _service;

    public DomainCrudBoltPushSource(IBoltBaseTablesService service)
    {
        _service = service;
    }

    public string Name => "DomainCruds";

    public int Order => 1001;

    public Task<IReadOnlyList<Guid>> GetIdsAsync(CancellationToken cancellationToken) => _service.GetDomainCrudIdsAsync(cancellationToken);

    public Task<ApiResponse> PushAsync(Guid id, CancellationToken cancellationToken) => _service.UpdateBoltDomainCrud(id, cancellationToken);
}

public sealed class DomainDynamicApiBoltPushSource : IBoltPushSource
{
    private readonly IBoltBaseTablesService _service;

    public DomainDynamicApiBoltPushSource(IBoltBaseTablesService service)
    {
        _service = service;
    }

    public string Name => "DomainDynamicApis";

    public int Order => 1002;

    public Task<IReadOnlyList<Guid>> GetIdsAsync(CancellationToken cancellationToken) => _service.GetDomainDynamicApiIdsAsync(cancellationToken);

    public Task<ApiResponse> PushAsync(Guid id, CancellationToken cancellationToken) => _service.UpdateBoltDomainDynamicApi(id, cancellationToken);
}
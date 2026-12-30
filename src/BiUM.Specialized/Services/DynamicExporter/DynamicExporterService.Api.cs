using BiUM.Contract.Models.Api;
using BiUM.Core.Common.Utils;
using BiUM.Core.Constants;
using BiUM.Infrastructure.Common.Models;
using BiUM.Specialized.Common.DynamicExporter;
using BiUM.Specialized.Common.Models;
using BiUM.Specialized.Common.Utils;
using BiUM.Specialized.Database;
using Microsoft.EntityFrameworkCore;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Linq.Expressions;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace BiUM.Specialized.Services.DynamicExporter;

public partial class DynamicExporterService
{
    internal const string ExportSourceNotAllowedMessage = "export_source_not_allowed";

    internal const string ExportUserRequiredMessage = "export_user_required";

    internal const string ExportEncryptionKeyRequiredMessage = "export_encryption_key_required";

    public async Task<ApiResponse<DynamicExportRequestDto>> SaveExportRequestAsync(
        SaveExportRequestCommand command,
        CancellationToken cancellationToken)
    {
        var response = new ApiResponse<DynamicExportRequestDto>();

        var userId = CorrelationContext.User?.Id;

        if (userId is null || userId == Guid.Empty)
        {
            await AddMessage(response, "export_user_required", cancellationToken);

            return response;
        }

        if (DynamicExportSources.TryGetKey(command.SourceUrl, out _))
        {
            await AddMessage(response, ExportSourceNotAllowedMessage, cancellationToken);

            return response;
        }

        var sourceMicroserviceId = command.SourceMicroserviceId;

        if ((sourceMicroserviceId is null || sourceMicroserviceId == Guid.Empty)
            && command.SourceParameters?.TryGetValue("microserviceId", out var microserviceIdValue) == true)
        {
            _ = Guid.TryParse(microserviceIdValue?.ToString(), out var parsedMicroserviceId);
            sourceMicroserviceId = parsedMicroserviceId == Guid.Empty ? null : parsedMicroserviceId;
        }

        var sanitizedSourceParameters = SanitizeSourceParametersForStorage(command.SourceParameters);

        var request = new DomainDynamicExportRequest
        {
            Id = GuidGenerator.New(),
            ApplicationId = command.ApplicationId ?? (CorrelationContext.ApplicationId != Guid.Empty ? CorrelationContext.ApplicationId : Guid.Empty),
            Name = command.Name,
            Status = Ids.Parameter.DynamicExportRequestStatus.Values.Pending,
            SourceUrl = command.SourceUrl,
            SourceMicroserviceId = sourceMicroserviceId,
            SourceParameters = sanitizedSourceParameters.Count == 0 ? null : JsonSerializer.Serialize(sanitizedSourceParameters),
            Format = string.IsNullOrWhiteSpace(command.Format) ? "xlsx" : command.Format.Trim().ToLowerInvariant(),
            ExpiresAt = DateTime.UtcNow.AddDays(_options.TtlDays)
        };

        _ = DbContext.DomainDynamicExportRequests.Add(request);
        _ = await DbContext.SaveChangesAsync(cancellationToken);

        response.Value = MapRequest(request);

        return response;
    }

    public async Task<DynamicExportRequestDto> QueueSourceExportAsync(QueueSourceExportCommand command, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(command.SourceKey))
        {
            throw new ArgumentException("The export source key is required.", nameof(command));
        }

        var userId = CorrelationContext.User?.Id;

        if (userId is null || userId == Guid.Empty)
        {
            throw new InvalidOperationException(ExportUserRequiredMessage);
        }

        if (command.Payload is not null && string.IsNullOrEmpty(BiAppOptions.EncryptionKey))
        {
            throw new InvalidOperationException(ExportEncryptionKeyRequiredMessage);
        }

        var request = new DomainDynamicExportRequest
        {
            Id = GuidGenerator.New(),
            TenantId = command.TenantId ?? CorrelationContext.TenantId ?? Guid.Empty,
            ApplicationId = command.ApplicationId ?? CorrelationContext.ApplicationId,
            Name = string.IsNullOrWhiteSpace(command.Name) ? "Export" : command.Name.Trim(),
            Status = Ids.Parameter.DynamicExportRequestStatus.Values.Pending,
            SourceUrl = DynamicExportSources.Url(command.SourceKey.Trim()),
            SourceParameters = command.Payload is null ? null : EncryptionHelper.Encrypt(command.Payload, BiAppOptions.EncryptionKey),
            Format = DynamicExportFormats.Normalize(command.Format),
            ExpiresAt = DateTime.UtcNow.AddDays(_options.TtlDays)
        };

        _ = DbContext.DomainDynamicExportRequests.Add(request);
        await SaveChangesInUnitOfWorkAsync(cancellationToken);

        return MapRequest(request);
    }

    public async Task<ApiResponse<DynamicExportRequestDto>> GetExportRequestAsync(GetExportRequestQuery query, CancellationToken cancellationToken)
    {
        var response = new ApiResponse<DynamicExportRequestDto>();
        var request = await FindOwnedRequestAsync(query.Id ?? Guid.Empty, cancellationToken);

        if (request is null)
        {
            await AddMessage(response, "export_request_not_found", cancellationToken);

            return response;
        }

        response.Value = MapRequest(request);

        await PrepareForDisplayAsync([response.Value], cancellationToken);

        return response;
    }

    public async Task<PaginatedApiResponse<DynamicExportRequestDto>> GetExportRequestsAsync(
        GetExportRequestsQuery query,
        CancellationToken cancellationToken)
    {
        if (!TryGetOwnedExportScope(out _))
        {
            return new PaginatedApiResponse<DynamicExportRequestDto>();
        }

        var requests = OwnedExportRequests();

        if (query.StatusId is Guid statusId && statusId != Guid.Empty)
        {
            requests = requests.Where(r => r.Status == statusId);
        }

        var response = await requests
            .OrderByDescending(r => r.Created)
            .ToPaginatedListAsync<DomainDynamicExportRequest, DynamicExportRequestDto>(
                PaginationQuery.ToPageBaseQuery(query.PageStart, query.PageSize),
                Mapper,
                cancellationToken: cancellationToken);

        await PrepareForDisplayAsync(response.Value ?? [], cancellationToken);

        return response;
    }

    private async Task PrepareForDisplayAsync(IReadOnlyList<DynamicExportRequestDto> requests, CancellationToken cancellationToken)
    {
        var translations = new Dictionary<string, string?>(StringComparer.Ordinal);

        foreach (var request in requests)
        {
            if (DynamicExportSources.TryGetKey(request.SourceUrl, out _))
            {
                request.SourceParameters = null;
            }

            if (request.ErrorMessage is not { Length: > 0 } code || !IsMessageCode(code))
            {
                continue;
            }

            if (!translations.TryGetValue(code, out var translated))
            {
                translated = await TranslationService.GetValueAsync(code, cancellationToken);
                translations[code] = translated;
            }

            if (!string.IsNullOrWhiteSpace(translated))
            {
                request.ErrorMessage = translated;
            }
        }
    }

    private static bool IsMessageCode(string value) => value.Length <= 100 && value.All(character => character is >= 'a' and <= 'z' or >= '0' and <= '9' or '_');

    public async Task<ApiResponse> DeleteExportRequestAsync(DeleteExportRequestCommand command, CancellationToken cancellationToken)
    {
        var response = new ApiResponse();
        var id = command.Id ?? Guid.Empty;
        var request = await FindOwnedRequestAsync(id, cancellationToken);

        if (request is null)
        {
            await AddMessage(response, "export_request_not_found", cancellationToken);

            return response;
        }

        var file = await DbContext.DomainDynamicExportFiles
            .FirstOrDefaultAsync(f => f.ExportRequestId == id, cancellationToken);

        if (file is not null)
        {
            _ = DbContext.DomainDynamicExportFiles.Remove(file);
        }

        _ = DbContext.DomainDynamicExportRequests.Remove(request);
        _ = await DbContext.SaveChangesAsync(cancellationToken);

        return response;
    }

    public async Task<ApiResponse<ExportDto>> DownloadAsync(DownloadExportRequestQuery query, CancellationToken cancellationToken)
    {
        var response = new ApiResponse<ExportDto>();
        var id = query.Id ?? Guid.Empty;
        var request = await FindOwnedRequestAsync(id, cancellationToken);

        if (request is null)
        {
            await AddMessage(response, "export_request_not_found", cancellationToken);

            return response;
        }

        if (request.Status != Ids.Parameter.DynamicExportRequestStatus.Values.Ready)
        {
            await AddMessage(response, "export_not_ready", cancellationToken);

            return response;
        }

        var file = await DbContext.DomainDynamicExportFiles
            .AsNoTracking()
            .FirstOrDefaultAsync(f => f.ExportRequestId == id, cancellationToken);

        if (file?.Content is null || file.Content.Length == 0)
        {
            await AddMessage(response, "export_file_not_found", cancellationToken);

            return response;
        }

        var fileName = request.FileName ?? $"{request.Name}.xlsx";
        var mimeType = request.MimeType ?? "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet";

        response.Value = ExportHelper.Export(fileName, mimeType, file.Content);

        return response;
    }

    private async Task<DomainDynamicExportRequest?> FindOwnedRequestAsync(Guid id, CancellationToken cancellationToken)
    {
        if (!TryGetOwnedExportScope(out _))
        {
            return null;
        }

        return await OwnedExportRequests()
           .FirstOrDefaultAsync(r => r.Id == id, cancellationToken);
    }

    private IQueryable<DomainDynamicExportRequest> OwnedExportRequests()
    {
        var scope = BuildOwnedExportScopeFilter();

        return DbContext.DomainDynamicExportRequests.Where(scope);
    }

    private bool TryGetOwnedExportScope(out Guid userId)
    {
        userId = CorrelationContext.User?.Id ?? Guid.Empty;

        return userId != Guid.Empty;
    }

    private Expression<Func<DomainDynamicExportRequest, bool>> BuildOwnedExportScopeFilter()
    {
        var userId = CorrelationContext.User?.Id ?? Guid.Empty;
        var tenantId = CorrelationContext.TenantId ?? Guid.Empty;
        var applicationId = CorrelationContext.ApplicationId;

        return r =>
            r.CreatedBy == userId &&
            r.TenantId == tenantId &&
            r.ApplicationId == applicationId;
    }

    private static DynamicExportRequestDto MapRequest(DomainDynamicExportRequest request)
    {
        return new DynamicExportRequestDto
        {
            Id = request.Id,
            ApplicationId = request.ApplicationId,
            Name = request.Name,
            Status = request.Status,
            SourceUrl = request.SourceUrl,
            SourceMicroserviceId = request.SourceMicroserviceId,
            SourceParameters = DynamicExportSources.TryGetKey(request.SourceUrl, out _) ? null : request.SourceParameters,
            Format = request.Format,
            FileName = request.FileName,
            MimeType = request.MimeType,
            RowCount = request.RowCount,
            SourceTotalCount = request.SourceTotalCount,
            Truncated = request.Truncated,
            ErrorMessage = request.ErrorMessage,
            ExpiresAt = request.ExpiresAt
        };
    }
}
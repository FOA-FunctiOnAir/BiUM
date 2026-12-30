using BiUM.Contract.Models.Api;
using BiUM.Core.Common.Utils;
using BiUM.Core.Constants;
using BiUM.Infrastructure.Common.Models;
using BiUM.Specialized.Database;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Query;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Linq.Expressions;
using System.Security.Cryptography;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace BiUM.Specialized.Services.DynamicExporter;

public sealed class DynamicExportBackgroundService : BackgroundService
{
    private readonly IServiceProvider _serviceProvider;
    private readonly ILogger<DynamicExportBackgroundService> _logger;

    public DynamicExportBackgroundService(IServiceProvider serviceProvider, ILogger<DynamicExportBackgroundService> logger)
    {
        _serviceProvider = serviceProvider;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await Task.Delay(TimeSpan.FromSeconds(10), stoppingToken);

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                using var scope = _serviceProvider.CreateScope();
                var exporter = scope.ServiceProvider.GetRequiredService<IDynamicExporterService>();
                await exporter.ProcessPendingExportsAsync(stoppingToken);
                await exporter.ExpireOldExportsAsync(stoppingToken);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Dynamic export background loop failed");
            }

            await Task.Delay(TimeSpan.FromSeconds(10), stoppingToken);
        }
    }
}

public partial class DynamicExporterService
{
    internal const string ExportTimeoutMessage = "export_timeout";

    internal const string ExportSourceNotFoundMessage = "export_source_not_found";

    internal static readonly string InstanceName = Environment.MachineName;

    private static readonly TimeSpan ClaimHeartbeatInterval = TimeSpan.FromMinutes(1);

    public async Task ProcessPendingExportsAsync(CancellationToken cancellationToken)
    {
        await RequeueStaleExportsAsync(cancellationToken);

        var pendingIds = await DbContext.DomainDynamicExportRequests
            .AsNoTracking()
            .Where(r => r.Status == Ids.Parameter.DynamicExportRequestStatus.Values.Pending)
            .OrderBy(r => r.Created)
            .Select(r => r.Id)
            .Take(5)
            .ToListAsync(cancellationToken);

        foreach (var id in pendingIds)
        {
            cancellationToken.ThrowIfCancellationRequested();

            var request = await TryClaimAsync(id, cancellationToken);

            if (request is null)
            {
                continue;
            }

            await ProcessSingleExportAsync(request, cancellationToken);
        }
    }

    internal async Task RequeueStaleExportsAsync(CancellationToken cancellationToken)
    {
        var staleBefore = DateTime.UtcNow.AddMinutes(-Math.Max(1, _options.StaleClaimMinutes));
        var maxAttempts = Math.Max(1, _options.MaxAttempts);
        var processing = Ids.Parameter.DynamicExportRequestStatus.Values.Processing;
        var pending = Ids.Parameter.DynamicExportRequestStatus.Values.Pending;
        var failed = Ids.Parameter.DynamicExportRequestStatus.Values.Failed;

        _ = await UpdateRequestsAsync(
            r => r.Status == processing && (r.ClaimedAt == null || r.ClaimedAt < staleBefore) && r.AttemptCount >= maxAttempts,
            r =>
            {
                r.Status = failed;
                r.ErrorMessage = ExportTimeoutMessage;
            },
            s => s
                .SetProperty(r => r.Status, failed)
                .SetProperty(r => r.ErrorMessage, ExportTimeoutMessage),
            cancellationToken);

        _ = await UpdateRequestsAsync(
            r => r.Status == processing && (r.ClaimedAt == null || r.ClaimedAt < staleBefore) && r.AttemptCount < maxAttempts,
            r =>
            {
                r.Status = pending;
                r.ClaimedAt = null;
                r.ClaimedBy = null;
            },
            s => s
                .SetProperty(r => r.Status, pending)
                .SetProperty(r => r.ClaimedAt, (DateTime?)null)
                .SetProperty(r => r.ClaimedBy, (string?)null),
            cancellationToken);
    }

    internal async Task<DomainDynamicExportRequest?> TryClaimAsync(Guid id, CancellationToken cancellationToken)
    {
        var now = DateTime.UtcNow;
        var pending = Ids.Parameter.DynamicExportRequestStatus.Values.Pending;
        var processing = Ids.Parameter.DynamicExportRequestStatus.Values.Processing;

        var claimed = await UpdateRequestsAsync(
            r => r.Id == id && r.Status == pending,
            r =>
            {
                r.Status = processing;
                r.ClaimedAt = now;
                r.ClaimedBy = InstanceName;
                r.AttemptCount++;
            },
            s => s
                .SetProperty(r => r.Status, processing)
                .SetProperty(r => r.ClaimedAt, now)
                .SetProperty(r => r.ClaimedBy, InstanceName)
                .SetProperty(r => r.AttemptCount, r => r.AttemptCount + 1),
            cancellationToken);

        if (claimed != 1)
        {
            return null;
        }

        return await DbContext.DomainDynamicExportRequests.FirstOrDefaultAsync(r => r.Id == id, cancellationToken);
    }

    private async Task<bool> RefreshClaimAsync(Guid id, CancellationToken cancellationToken)
    {
        var now = DateTime.UtcNow;
        var processing = Ids.Parameter.DynamicExportRequestStatus.Values.Processing;

        var refreshed = await UpdateRequestsAsync(
            r => r.Id == id && r.Status == processing && r.ClaimedBy == InstanceName,
            r => r.ClaimedAt = now,
            s => s.SetProperty(r => r.ClaimedAt, now),
            cancellationToken);

        return refreshed == 1;
    }

    private async Task<int> UpdateRequestsAsync(
        Expression<Func<DomainDynamicExportRequest, bool>> predicate,
        Action<DomainDynamicExportRequest> apply,
        Action<UpdateSettersBuilder<DomainDynamicExportRequest>> setters,
        CancellationToken cancellationToken)
    {
        if (DbContext.Database.IsInMemory())
        {
            var requests = await DbContext.DomainDynamicExportRequests.Where(predicate).ToListAsync(cancellationToken);

            foreach (var request in requests)
            {
                apply(request);
            }

            if (requests.Count > 0)
            {
                await SaveChangesInUnitOfWorkAsync(cancellationToken);
            }

            return requests.Count;
        }

        return await DbContext.DomainDynamicExportRequests.Where(predicate).ExecuteUpdateAsync(setters, cancellationToken);
    }

    public async Task ExpireOldExportsAsync(CancellationToken cancellationToken)
    {
        var now = DateTime.UtcNow;
        var expired = await DbContext.DomainDynamicExportRequests
            .Where(r => r.ExpiresAt != null && r.ExpiresAt < now && r.Status != Ids.Parameter.DynamicExportRequestStatus.Values.Expired)
            .Take(20)
            .ToListAsync(cancellationToken);

        foreach (var request in expired)
        {
            request.Status = Ids.Parameter.DynamicExportRequestStatus.Values.Expired;
            request.ErrorMessage = null;

            var file = await DbContext.DomainDynamicExportFiles
                .FirstOrDefaultAsync(f => f.ExportRequestId == request.Id, cancellationToken);

            if (file is not null)
            {
                _ = DbContext.DomainDynamicExportFiles.Remove(file);
            }
        }

        if (expired.Count > 0)
        {
            await SaveChangesInUnitOfWorkAsync(cancellationToken);
        }
    }

    private async Task ProcessSingleExportAsync(DomainDynamicExportRequest request, CancellationToken cancellationToken)
    {
        IDynamicExportSource? source = null;
        DynamicExportSourceContext? sourceContext = null;

        try
        {
            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeoutCts.CancelAfter(TimeSpan.FromMinutes(_options.TotalJobTimeoutMinutes));

            if (DynamicExportSources.TryGetKey(request.SourceUrl, out var sourceKey))
            {
                source = FindSource(sourceKey);
                sourceContext = CreateSourceContext(request);

                await ProcessSourceExportAsync(request, source, sourceContext, timeoutCts.Token);
            }
            else
            {
                await ProcessHttpExportAsync(request, timeoutCts.Token);
            }
        }
        catch (DynamicExportClaimLostException)
        {
            DbContext.DomainDynamicExportRequests.Entry(request).State = EntityState.Detached;

            return;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            request.Status = Ids.Parameter.DynamicExportRequestStatus.Values.Pending;
            request.ClaimedAt = null;
            request.ClaimedBy = null;
            request.AttemptCount = Math.Max(0, request.AttemptCount - 1);
        }
        catch (Exception ex)
        {
            request.Status = Ids.Parameter.DynamicExportRequestStatus.Values.Failed;
            request.ErrorMessage = ex.Message;
        }

        await SaveChangesInUnitOfWorkAsync(CancellationToken.None);

        if (source is not null && sourceContext is not null)
        {
            await NotifySourceAsync(request, source, sourceContext);
        }
    }

    private async Task NotifySourceAsync(DomainDynamicExportRequest request, IDynamicExportSource source, DynamicExportSourceContext context)
    {
        var ready = request.Status == Ids.Parameter.DynamicExportRequestStatus.Values.Ready;

        if (!ready && request.Status != Ids.Parameter.DynamicExportRequestStatus.Values.Failed)
        {
            return;
        }

        try
        {
            await source.CompletedAsync(context, ready, request.ErrorMessage, CancellationToken.None);
        }
        catch (Exception ex)
        {
            _serviceProvider.GetService<ILogger<DynamicExporterService>>()?.LogWarning(ex, "The export source {SourceKey} could not handle the completion of request {RequestId}", source.Key, request.Id);
        }
    }

    private async Task ProcessHttpExportAsync(DomainDynamicExportRequest request, CancellationToken cancellationToken)
    {
        var rows = new List<IDictionary<string, object?>>();
        var pageStart = 0;
        var truncated = false;
        int? sourceTotal = null;

        var sourceParameters = BuildSourceParameters(request.SourceParameters);
        var lastHeartbeat = DateTime.UtcNow;

        for (var page = 0; page < _options.MaxFetchPages; page++)
        {
            cancellationToken.ThrowIfCancellationRequested();

            if (DateTime.UtcNow - lastHeartbeat >= ClaimHeartbeatInterval)
            {
                if (!await RefreshClaimAsync(request.Id, cancellationToken))
                {
                    throw new DynamicExportClaimLostException();
                }

                lastHeartbeat = DateTime.UtcNow;
            }

            var responseJson = await FetchSourcePageAsync(
                request.SourceUrl,
                sourceParameters,
                pageStart,
                _options.FetchPageSize,
                cancellationToken);
            var pageRows = DynamicExportExcelWriter.ExtractRowsFromApiResponse(responseJson);

            if (page == 0)
            {
                sourceTotal = TryReadTotalCount(responseJson);
            }

            if (pageRows.Count == 0)
            {
                break;
            }

            foreach (var row in pageRows)
            {
                if (rows.Count >= _options.MaxExportRows)
                {
                    truncated = true;
                    break;
                }

                rows.Add(row);
            }

            if (truncated)
            {
                break;
            }

            if (sourceTotal is int total && rows.Count >= total)
            {
                break;
            }

            if (!sourceTotal.HasValue && pageRows.Count < _options.FetchPageSize)
            {
                break;
            }

            pageStart += pageRows.Count;
        }

        var timeZone = ExportTimeZone();
        var format = DynamicExportFormats.Normalize(request.Format);

        if (format is DynamicExportFormats.Csv or DynamicExportFormats.Pdf or DynamicExportFormats.Docx)
        {
            var writer = DynamicExportWriters.Find(format, _serviceProvider) ?? throw new InvalidOperationException(DynamicExportWriters.FormatNotSupportedMessage);

            if (DynamicExportFormats.IsDocument(format) && rows.Count > _options.MaxDocumentRows)
            {
                rows = rows.Take(_options.MaxDocumentRows).ToList();
                truncated = true;
            }

            var document = DynamicExportDocument.FromRows(request.Name, rows, truncated, sourceTotal);

            await StoreFileAsync(request, writer.Write(document, timeZone), $"{SanitizeFileName(request.Name)}.{writer.Format}", writer.MimeType, document, cancellationToken);

            return;
        }

        var bytes = DynamicExportExcelWriter.WriteRows(rows, timeZone);

        await StoreFileAsync(
            request,
            bytes,
            $"{SanitizeFileName(request.Name)}.{request.Format}",
            "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet",
            new DynamicExportDocument { Title = request.Name, RowCount = rows.Count, SourceTotalCount = sourceTotal, Truncated = truncated },
            cancellationToken);
    }

    private IDynamicExportSource FindSource(string sourceKey) =>
        _serviceProvider.GetServices<IDynamicExportSource>().FirstOrDefault(item => string.Equals(item.Key, sourceKey, StringComparison.OrdinalIgnoreCase))
        ?? throw new InvalidOperationException(ExportSourceNotFoundMessage);

    private DynamicExportSourceContext CreateSourceContext(DomainDynamicExportRequest request)
    {
        var format = DynamicExportFormats.Normalize(request.Format);
        var lastHeartbeat = DateTime.UtcNow;

        async Task KeepAliveAsync(CancellationToken token)
        {
            token.ThrowIfCancellationRequested();

            if (DateTime.UtcNow - lastHeartbeat < ClaimHeartbeatInterval)
            {
                return;
            }

            if (!await RefreshClaimAsync(request.Id, token))
            {
                throw new DynamicExportClaimLostException();
            }

            lastHeartbeat = DateTime.UtcNow;
        }

        return new DynamicExportSourceContext
        {
            RequestId = request.Id,
            Name = request.Name,
            Format = format,
            Payload = DecryptPayload(request),
            TenantId = request.TenantId,
            ApplicationId = request.ApplicationId,
            UserId = request.CreatedBy ?? Guid.Empty,
            MaxRows = DynamicExportFormats.IsDocument(format) ? Math.Min(_options.MaxExportRows, _options.MaxDocumentRows) : _options.MaxExportRows,
            KeepAliveAsync = KeepAliveAsync
        };
    }

    private string? DecryptPayload(DomainDynamicExportRequest request)
    {
        if (string.IsNullOrEmpty(request.SourceParameters) || string.IsNullOrEmpty(BiAppOptions.EncryptionKey))
        {
            return null;
        }

        try
        {
            return EncryptionHelper.Decrypt(request.SourceParameters, BiAppOptions.EncryptionKey);
        }
        catch (Exception ex) when (ex is FormatException or CryptographicException or ArgumentException)
        {
            _serviceProvider.GetService<ILogger<DynamicExporterService>>()?.LogWarning(ex, "The payload of export request {RequestId} could not be decrypted", request.Id);

            return null;
        }
    }

    private async Task ProcessSourceExportAsync(DomainDynamicExportRequest request, IDynamicExportSource source, DynamicExportSourceContext context, CancellationToken cancellationToken)
    {
        var writer = DynamicExportWriters.Find(context.Format, _serviceProvider) ?? throw new InvalidOperationException(DynamicExportWriters.FormatNotSupportedMessage);
        var document = await source.BuildAsync(context, cancellationToken);

        await context.KeepAliveAsync(cancellationToken);

        var timeZone = UserTimeZone.Resolve(document.TimeZoneId) ?? ExportTimeZone();

        await StoreFileAsync(request, writer.Write(document, timeZone), $"{SanitizeFileName(request.Name)}.{writer.Format}", writer.MimeType, document, cancellationToken);
    }

    private async Task StoreFileAsync(DomainDynamicExportRequest request, byte[] bytes, string fileName, string mimeType, DynamicExportDocument document, CancellationToken cancellationToken)
    {
        var file = await DbContext.DomainDynamicExportFiles
            .FirstOrDefaultAsync(f => f.ExportRequestId == request.Id, cancellationToken);

        if (file is null)
        {
            file = new DomainDynamicExportFile
            {
                ExportRequestId = request.Id,
                Content = bytes
            };
            _ = DbContext.DomainDynamicExportFiles.Add(file);
        }
        else
        {
            file.Content = bytes;
            _ = DbContext.DomainDynamicExportFiles.Update(file);
        }

        request.Status = Ids.Parameter.DynamicExportRequestStatus.Values.Ready;
        request.FileName = fileName;
        request.MimeType = mimeType;
        request.RowCount = document.RowCount;
        request.SourceTotalCount = document.SourceTotalCount;
        request.Truncated = document.Truncated;
        request.ErrorMessage = null;
    }

    private static TimeZoneInfo ExportTimeZone() => UserTimeZone.Current ?? UserTimeZone.Resolve(UserTimeZone.DefaultTimeZoneId) ?? TimeZoneInfo.Utc;

    private Task SaveChangesInUnitOfWorkAsync(CancellationToken cancellationToken) =>
        _unitOfWorkRunner.RunAsync(() => DbContext.SaveChangesAsync(cancellationToken), cancellationToken);

    private async Task<string> FetchSourcePageAsync(
        string sourceUrl,
        Dictionary<string, dynamic> parameters,
        int pageStart,
        int pageSize,
        CancellationToken cancellationToken)
    {
        var pageParameters = new Dictionary<string, dynamic>(parameters, StringComparer.OrdinalIgnoreCase);
        var q = TryExtractSearchQuery(pageParameters);

        var response = await _httpClientsService.GetContent(
            sourceUrl,
            pageParameters,
            external: false,
            q: q,
            pageStart: pageStart,
            pageSize: pageSize,
            cancellationToken: cancellationToken);

        if (!response.Success)
        {
            throw new InvalidOperationException(GetExportFetchErrorMessage(response));
        }

        if (string.IsNullOrWhiteSpace(response.Value))
        {
            throw new InvalidOperationException("export_fetch_failed");
        }

        return response.Value;
    }

    private static string GetExportFetchErrorMessage(ApiResponse response)
    {
        if (response.Messages.Count == 0)
        {
            return "export_fetch_failed";
        }

        return response.Messages[0].Message ?? "export_fetch_failed";
    }

    private static Dictionary<string, dynamic> BuildSourceParameters(string? sourceParametersJson)
    {
        var parameters = new Dictionary<string, dynamic>(StringComparer.OrdinalIgnoreCase);

        if (string.IsNullOrWhiteSpace(sourceParametersJson))
        {
            return parameters;
        }

        var parsed = JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(sourceParametersJson);

        if (parsed is null)
        {
            return parameters;
        }

        foreach (var (key, value) in parsed)
        {
            if (IsReservedSourceParameterKey(key))
            {
                continue;
            }

            if (!TryConvertJsonElementToQueryValue(value, out var converted) || !IsNonEmptyQueryValue(converted))
            {
                continue;
            }

            parameters[key] = converted!;
        }

        return parameters;
    }

    internal static Dictionary<string, object?> SanitizeSourceParametersForStorage(Dictionary<string, object?>? sourceParameters)
    {
        if (sourceParameters is null or { Count: 0 })
        {
            return [];
        }

        var sanitized = new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase);

        foreach (var (key, value) in sourceParameters)
        {
            if (IsReservedSourceParameterKey(key))
            {
                continue;
            }

            if (!TryNormalizeSourceParameterValue(value, out var normalized) || !IsNonEmptyQueryValue(normalized))
            {
                continue;
            }

            sanitized[key] = normalized;
        }

        return sanitized;
    }

    private static bool TryNormalizeSourceParameterValue(object? value, out object? normalized)
    {
        normalized = value;

        if (value is null)
        {
            return false;
        }

        if (value is JsonElement element)
        {
            if (!TryConvertJsonElementToQueryValue(element, out var converted))
            {
                return false;
            }

            normalized = converted;

            return true;
        }

        if (value is string stringValue)
        {
            return !string.IsNullOrWhiteSpace(stringValue);
        }

        return true;
    }

    private static bool IsReservedSourceParameterKey(string key) =>
        key.Equals("pageStart", StringComparison.OrdinalIgnoreCase)
        || key.Equals("pageSize", StringComparison.OrdinalIgnoreCase)
        || key.Equals("microserviceId", StringComparison.OrdinalIgnoreCase)
        || key.Equals("MicroserviceId", StringComparison.OrdinalIgnoreCase)
        || key.Equals("dataTableInstance", StringComparison.OrdinalIgnoreCase);

    private static bool TryConvertJsonElementToQueryValue(JsonElement value, out dynamic? converted)
    {
        converted = value.ValueKind switch
        {
            JsonValueKind.String => value.GetString(),
            JsonValueKind.Number when value.TryGetInt64(out var l) => l,
            JsonValueKind.True => true,
            JsonValueKind.False => false,
            JsonValueKind.Null => null,
            JsonValueKind.Object => TryExtractScalarFromJsonObject(value),
            JsonValueKind.Array => value.GetRawText(),
            _ => value.GetRawText()
        };

        return converted is not null || value.ValueKind is JsonValueKind.False;
    }

    private static string? TryExtractScalarFromJsonObject(JsonElement value)
    {
        foreach (var propertyName in new[] { "id", "Id", "value", "Value", "key", "Key" })
        {
            if (!value.TryGetProperty(propertyName, out var property))
            {
                continue;
            }

            if (property.ValueKind == JsonValueKind.String)
            {
                return property.GetString();
            }

            if (property.ValueKind == JsonValueKind.Number && property.TryGetInt64(out var number))
            {
                return number.ToString();
            }
        }

        return null;
    }

    private static bool IsNonEmptyQueryValue(dynamic? value) =>
        value switch
        {
            null => false,
            string stringValue => !string.IsNullOrWhiteSpace(stringValue),
            _ => true
        };

    private static string? TryExtractSearchQuery(Dictionary<string, dynamic> parameters)
    {
        if (parameters.Remove("q", out var qValue) || parameters.Remove("Q", out qValue))
        {
            var q = qValue?.ToString();

            return string.IsNullOrWhiteSpace(q) ? null : q;
        }

        return null;
    }

    private static int? TryReadTotalCount(string responseJson)
    {
        using var doc = JsonDocument.Parse(responseJson);

        if (doc.RootElement.TryGetProperty("totalCount", out var total) && total.TryGetInt32(out var count))
        {
            return count;
        }

        return null;
    }

    private static string SanitizeFileName(string name)
    {
        foreach (var ch in Path.GetInvalidFileNameChars())
        {
            name = name.Replace(ch, '_');
        }

        return string.IsNullOrWhiteSpace(name) ? "export" : name.Trim();
    }
}
using BiUM.Contract.Models.Api;
using BiUM.Contract.Models.MessageBroker;
using BiUM.Core.Caching.Redis;
using BiUM.Core.Constants;
using BiUM.Specialized.Common;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading;
using System.Threading.Tasks;

namespace BiUM.Specialized.Services.RedisAdmin;

public class RedisAdminService : InfrastructureBase, IRedisAdminService
{
    private const int DefaultPageSize = 20;
    private const int MaxPageSize = 200;
    private const int ListScanLimit = 10_000;
    private const int DeleteScanLimit = 100_000;
    private const int ItemLimit = 500;
    private const int ValueLengthLimit = 200_000;
    private const int PreviewSampleSize = 20;

    private static readonly JsonSerializerOptions ItemsJsonOptions = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };

    private readonly RedisAdminOptions _options;
    private readonly IRedisKeyAdmin? _redis;

    public RedisAdminService(IServiceProvider serviceProvider)
        : base(serviceProvider)
    {
        _options = serviceProvider.GetRequiredService<IOptions<RedisAdminOptions>>().Value;
        _redis = serviceProvider.GetService<IRedisClient>() as IRedisKeyAdmin;
    }

    public async Task<PaginatedApiResponse<RedisKeyDto>> GetKeysAsync(RedisKeysQuery query, CancellationToken cancellationToken)
    {
        var deniedCode = GetDeniedMessageCode();

        if (deniedCode is not null)
        {
            var denied = new PaginatedApiResponse<RedisKeyDto>();

            await AddMessage(denied, deniedCode, cancellationToken);

            return denied;
        }

        var pageStart = query.PageStart is > 0 ? query.PageStart.Value : 0;
        var pageSize = query.PageSize is > 0 ? Math.Min(query.PageSize.Value, MaxPageSize) : DefaultPageSize;
        query = query with { PageStart = pageStart, PageSize = pageSize };

        var keys = await _redis!.ScanKeysAsync(ResolveListPattern(query), ListScanLimit);

        var ordered = query.SortDirection == SortDirection.Desc
            ? keys.OrderByDescending(k => k, StringComparer.Ordinal)
            : keys.OrderBy(k => k, StringComparer.Ordinal);

        var pageKeys = ordered.Skip(pageStart).Take(pageSize).ToList();
        var summaries = await _redis.DescribeKeysAsync(pageKeys);

        var items = summaries
            .Select(s => new RedisKeyDto
            {
                Key = s.Key,
                Type = s.Type,
                TtlSeconds = s.TtlSeconds,
                Size = s.Size,
                Protected = IsProtected(s.Key)
            })
            .ToList();

        return new PaginatedApiResponse<RedisKeyDto>(query, items, keys.Count);
    }

    public async Task<ApiResponse<RedisKeyDetailDto>> GetKeyAsync(string? key, CancellationToken cancellationToken)
    {
        var response = new ApiResponse<RedisKeyDetailDto>();

        if (await AddDeniedMessageAsync(response, cancellationToken))
        {
            return response;
        }

        var detail = string.IsNullOrWhiteSpace(key) ? null : await _redis!.GetKeyAsync(key, ItemLimit);

        if (detail is null)
        {
            await AddMessage(response, "redis_key_not_found", cancellationToken);

            return response;
        }

        var valueTruncated = detail.Value is { Length: > ValueLengthLimit };
        var items = detail.Items.Select(i => new RedisKeyItemDto { Field = i.Field, Value = i.Value, Score = i.Score }).ToList();

        response.Value = new RedisKeyDetailDto
        {
            Key = detail.Key,
            Type = detail.Type,
            TtlSeconds = detail.TtlSeconds,
            Size = detail.Size,
            Protected = IsProtected(detail.Key),
            Value = valueTruncated ? detail.Value![..ValueLengthLimit] : detail.Value,
            Items = items,
            ItemsJson = items.Count == 0 ? null : JsonSerializer.Serialize(items, ItemsJsonOptions),
            Truncated = detail.Truncated || valueTruncated
        };

        return response;
    }

    public async Task<ApiResponse> SetKeyTtlAsync(RedisKeyTtlCommand command, CancellationToken cancellationToken)
    {
        var response = new ApiResponse();

        if (await AddDeniedMessageAsync(response, cancellationToken) || await AddKeyMessageAsync(response, command.Key, cancellationToken))
        {
            return response;
        }

        if (command.TtlSeconds is <= 0)
        {
            await AddMessage(response, "redis_ttl_invalid", cancellationToken);

            return response;
        }

        var expiresIn = command.TtlSeconds is { } seconds ? TimeSpan.FromSeconds(seconds) : (TimeSpan?)null;

        _ = await _redis!.SetExpirationAsync(command.Key!, expiresIn);

        LogChange("SetKeyTtl", command.Key!, command.TtlSeconds?.ToString() ?? "persist");

        return response;
    }

    public async Task<ApiResponse> SetKeyValueAsync(RedisKeyValueCommand command, CancellationToken cancellationToken)
    {
        var response = new ApiResponse();

        if (await AddDeniedMessageAsync(response, cancellationToken) || await AddKeyMessageAsync(response, command.Key, cancellationToken))
        {
            return response;
        }

        var summary = (await _redis!.DescribeKeysAsync([command.Key!])).FirstOrDefault();
        var value = command.Value ?? string.Empty;

        switch (summary?.Type)
        {
            case "string":
                _ = await _redis.SetStringAsync(command.Key!, value);
                break;
            case "hash" when !string.IsNullOrEmpty(command.Field):
                _ = await _redis.SetHashFieldAsync(command.Key!, command.Field, value);
                break;
            default:
                await AddMessage(response, "redis_value_not_editable", cancellationToken);

                return response;
        }

        LogChange("SetKeyValue", command.Key!, command.Field ?? string.Empty);

        return response;
    }

    public async Task<ApiResponse> DeleteKeyAsync(RedisKeyCommand command, CancellationToken cancellationToken)
    {
        var response = new ApiResponse();

        if (await AddDeniedMessageAsync(response, cancellationToken) || await AddKeyMessageAsync(response, command.Key, cancellationToken))
        {
            return response;
        }

        _ = await _redis!.DeleteKeysAsync([command.Key!]);

        LogChange("DeleteKey", command.Key!, string.Empty);

        return response;
    }

    public async Task<ApiResponse<RedisDeletePreviewDto>> GetDeletePreviewAsync(string? pattern, CancellationToken cancellationToken)
    {
        var response = new ApiResponse<RedisDeletePreviewDto>();

        if (await AddDeniedMessageAsync(response, cancellationToken) || await AddPatternMessageAsync(response, pattern, cancellationToken))
        {
            return response;
        }

        var (deletable, protectedCount, limitReached) = await GetDeletableKeysAsync(pattern!);
        var sample = deletable.OrderBy(k => k, StringComparer.Ordinal).Take(PreviewSampleSize).ToList();

        response.Value = new RedisDeletePreviewDto
        {
            Pattern = pattern!.Trim(),
            Count = deletable.Count,
            ProtectedCount = protectedCount,
            LimitReached = limitReached,
            Sample = sample,
            SampleText = string.Join(Environment.NewLine, sample)
        };

        return response;
    }

    public async Task<ApiResponse<RedisDeleteResultDto>> DeleteKeysByPatternAsync(RedisPatternCommand command, CancellationToken cancellationToken)
    {
        var response = new ApiResponse<RedisDeleteResultDto>();

        if (await AddDeniedMessageAsync(response, cancellationToken) || await AddPatternMessageAsync(response, command.Pattern, cancellationToken))
        {
            return response;
        }

        var (deletable, protectedCount, _) = await GetDeletableKeysAsync(command.Pattern!);
        var deleted = await _redis!.DeleteKeysAsync(deletable);

        LogChange("DeleteKeysByPattern", command.Pattern!.Trim(), deleted.ToString());

        response.Value = new RedisDeleteResultDto
        {
            Deleted = deleted,
            Skipped = protectedCount
        };

        return response;
    }

    private async Task<(List<string> Deletable, int ProtectedCount, bool LimitReached)> GetDeletableKeysAsync(string pattern)
    {
        var keys = await _redis!.ScanKeysAsync(pattern.Trim(), DeleteScanLimit);
        var deletable = keys.Where(k => !IsProtected(k)).ToList();

        return (deletable, keys.Count - deletable.Count, keys.Count >= DeleteScanLimit);
    }

    private string? GetDeniedMessageCode()
    {
        if (!_options.Enabled || _redis is null)
        {
            return "redis_admin_disabled";
        }

        if (CorrelationContext.TenantId != Ids.Customer.System.Id)
        {
            return "redis_admin_system_tenant_required";
        }

        return null;
    }

    private async Task<bool> AddDeniedMessageAsync(ApiResponse response, CancellationToken cancellationToken)
    {
        var deniedCode = GetDeniedMessageCode();

        if (deniedCode is null)
        {
            return false;
        }

        await AddMessage(response, deniedCode, cancellationToken);

        return true;
    }

    private async Task<bool> AddKeyMessageAsync(ApiResponse response, string? key, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(key) || (await _redis!.DescribeKeysAsync([key])).Count == 0)
        {
            await AddMessage(response, "redis_key_not_found", cancellationToken);

            return true;
        }

        if (IsProtected(key))
        {
            await AddMessage(response, "redis_key_protected", cancellationToken);

            return true;
        }

        return false;
    }

    private async Task<bool> AddPatternMessageAsync(ApiResponse response, string? pattern, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(pattern) || pattern.Trim().All(c => c is '*' or '?'))
        {
            await AddMessage(response, "redis_delete_pattern_invalid", cancellationToken);

            return true;
        }

        return false;
    }

    private static string ResolveListPattern(RedisKeysQuery query)
    {
        if (!string.IsNullOrWhiteSpace(query.Pattern))
        {
            return query.Pattern.Trim();
        }

        return string.IsNullOrWhiteSpace(query.Q) ? "*" : $"*{query.Q.Trim()}*";
    }

    private bool IsProtected(string key)
    {
        return RedisKeyPattern.IsMatchAny(key, _options.ProtectedPatterns);
    }

    private void LogChange(string action, string target, string detail)
    {
        Logger.LogWarning(
            "Redis admin {Action} on {Target} ({Detail}) by user {UserId} in tenant {TenantId}.",
            action,
            target,
            detail,
            CorrelationContext.User?.Id,
            CorrelationContext.TenantId);
    }
}
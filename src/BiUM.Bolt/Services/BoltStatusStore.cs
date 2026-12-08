using BiUM.Core.Caching.Redis;
using BiUM.Core.Common.Configs;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace BiUM.Bolt.Services;

public interface IBoltStatusReader
{
    Task<IReadOnlyDictionary<string, BoltServiceStatusDto>> GetStatusesAsync(IEnumerable<string> serviceKeys);

    Task<BoltServiceStatusDto> GetStatusAsync(string serviceKey);

    Task<IReadOnlyList<BoltCompareItemDto>> GetCompareItemsAsync(string serviceKey);
}

public static class BoltServiceKey
{
    public static string Normalize(string? domainOrRootPath)
    {
        if (string.IsNullOrWhiteSpace(domainOrRootPath))
        {
            return string.Empty;
        }

        var value = domainOrRootPath.Trim().Trim('/');

        if (value.StartsWith("api/", StringComparison.OrdinalIgnoreCase))
        {
            value = value[4..];
        }

        var builder = new StringBuilder(value.Length);

        foreach (var c in value)
        {
            if (char.IsLetterOrDigit(c))
            {
                builder.Append(char.ToLowerInvariant(c));
            }
        }

        return builder.ToString();
    }
}

public sealed class BoltStatusStore : IBoltStatusReader
{
    public const string KeyPrefix = "bium:bolt-status:";

    public static readonly TimeSpan CompareTimeToLive = TimeSpan.FromDays(1);

    private const string PushPart = "push";
    private const string ComparePart = "compare";
    private const string CompareItemsPart = "compare-items";
    private const string EqualizePart = "equalize";

    private readonly IServiceProvider _serviceProvider;
    private readonly ILogger<BoltStatusStore> _logger;
    private readonly ConcurrentDictionary<string, object> _memory = new(StringComparer.Ordinal);
    private readonly bool _useRedis;

    public BoltStatusStore(IServiceProvider serviceProvider, IOptions<BiAppOptions> biAppOptions, ILogger<BoltStatusStore> logger)
    {
        _serviceProvider = serviceProvider;
        _logger = logger;
        ServiceKey = BoltServiceKey.Normalize(biAppOptions.Value.Domain);
        _useRedis = serviceProvider.GetService<IServiceProviderIsService>()?.IsService(typeof(IRedisClient)) is true;
    }

    public string ServiceKey { get; }

    public Task SavePushAsync(BoltBulkPushJobDto job) => SaveAsync(ServiceKey, PushPart, job, null);

    public Task SaveCompareAsync(BoltCompareJobDto job) => SaveAsync(ServiceKey, ComparePart, job, CompareTimeToLive);

    public Task SaveCompareItemsAsync(IReadOnlyList<BoltCompareItemDto> items) => SaveAsync(ServiceKey, CompareItemsPart, items.ToList(), CompareTimeToLive);

    public Task SaveEqualizeAsync(BoltEqualizeRunDto run) => SaveAsync(ServiceKey, EqualizePart, run, null);

    public Task<BoltCompareJobDto?> GetCompareAsync() => GetAsync<BoltCompareJobDto>(ServiceKey, ComparePart);

    public Task<BoltEqualizeRunDto?> GetEqualizeAsync() => GetAsync<BoltEqualizeRunDto>(ServiceKey, EqualizePart);

    public async Task<IReadOnlyList<BoltCompareItemDto>> GetCompareItemsAsync(string serviceKey)
    {
        return await GetAsync<List<BoltCompareItemDto>>(BoltServiceKey.Normalize(serviceKey), CompareItemsPart) ?? [];
    }

    public async Task<BoltServiceStatusDto> GetStatusAsync(string serviceKey)
    {
        var statuses = await GetStatusesAsync([serviceKey]);

        return statuses.Values.First();
    }

    public async Task<IReadOnlyDictionary<string, BoltServiceStatusDto>> GetStatusesAsync(IEnumerable<string> serviceKeys)
    {
        var keys = serviceKeys.Select(BoltServiceKey.Normalize).Where(k => k.Length > 0).Distinct(StringComparer.Ordinal).ToList();
        var result = new Dictionary<string, BoltServiceStatusDto>(StringComparer.Ordinal);

        if (keys.Count == 0)
        {
            return result;
        }

        var pushes = await GetManyAsync<BoltBulkPushJobDto>(keys, PushPart);
        var compares = await GetManyAsync<BoltCompareJobDto>(keys, ComparePart);
        var equalizes = await GetManyAsync<BoltEqualizeRunDto>(keys, EqualizePart);

        foreach (var key in keys)
        {
            result[key] = new BoltServiceStatusDto
            {
                ServiceKey = key,
                Push = pushes.GetValueOrDefault(key),
                Compare = compares.GetValueOrDefault(key),
                Equalize = equalizes.GetValueOrDefault(key)
            };
        }

        return result;
    }

    private static string BuildKey(string serviceKey, string part)
    {
        return $"{KeyPrefix}{serviceKey}:{part}";
    }

    private async Task SaveAsync<T>(string serviceKey, string part, T value, TimeSpan? timeToLive)
        where T : class
    {
        var key = BuildKey(serviceKey, part);

        _memory[key] = value;

        if (!_useRedis)
        {
            return;
        }

        try
        {
            await _serviceProvider.GetRequiredService<IRedisClient>().AddAsync(key, value, timeToLive);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Bolt status {Key} could not be written to Redis.", key);
        }
    }

    private async Task<T?> GetAsync<T>(string serviceKey, string part)
        where T : class
    {
        var values = await GetManyAsync<T>([serviceKey], part);

        return values.GetValueOrDefault(serviceKey);
    }

    private async Task<Dictionary<string, T>> GetManyAsync<T>(IReadOnlyList<string> serviceKeys, string part)
        where T : class
    {
        var result = new Dictionary<string, T>(StringComparer.Ordinal);

        if (_useRedis)
        {
            try
            {
                var redisKeys = serviceKeys.ToDictionary(k => BuildKey(k, part), k => k, StringComparer.Ordinal);
                var cached = await _serviceProvider.GetRequiredService<IRedisClient>().GetAllAsync<T>(redisKeys.Keys);

                foreach (var (redisKey, item) in cached)
                {
                    if (item?.Value is { } value && redisKeys.TryGetValue(redisKey, out var serviceKey))
                    {
                        result[serviceKey] = value;
                    }
                }

                return result;
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Bolt status ({Part}) could not be read from Redis.", part);
            }
        }

        foreach (var serviceKey in serviceKeys)
        {
            if (_memory.TryGetValue(BuildKey(serviceKey, part), out var value) && value is T typed)
            {
                result[serviceKey] = typed;
            }
        }

        return result;
    }
}
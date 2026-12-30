using BiUM.Core.Caching.Redis;
using BiUM.Core.Licensing;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace BiUM.Specialized.Services.Licensing;

public sealed class LicenseEntitlementStore
{
    private const string MemoryKeyPrefix = "bium:license:";

    private const string MissingKeyPrefix = "bium:license-missing:";

    private const string LastKnownMemoryKeyPrefix = "bium:license-last:";

    public static readonly TimeSpan MissingTtl = TimeSpan.FromSeconds(60);

    private readonly IMemoryCache _memoryCache;
    private readonly IServiceScopeFactory _serviceScopeFactory;
    private readonly IRedisClient? _redisClient;
    private readonly ILogger<LicenseEntitlementStore> _logger;
    private readonly ConcurrentDictionary<string, Lazy<Task<object?>>> _inFlight = new(StringComparer.Ordinal);

    public LicenseEntitlementStore(
        IMemoryCache memoryCache,
        IServiceScopeFactory serviceScopeFactory,
        ILogger<LicenseEntitlementStore> logger,
        IRedisClient? redisClient = null)
    {
        _memoryCache = memoryCache;
        _serviceScopeFactory = serviceScopeFactory;
        _logger = logger;
        _redisClient = redisClient;
    }

    public Task<HolderEntitlements?> GetEntitlementsAsync(Guid holderId)
    {
        var key = LicenseCacheKeys.HolderEntitlements(holderId);

        return GetOrLoadAsync(key, source => source.FetchEntitlementsAsync(holderId, CancellationToken.None));
    }

    public Task<IReadOnlyList<LicensePackageContent>?> GetPackageContentsAsync()
    {
        return GetOrLoadAsync(LicenseCacheKeys.PackageContents, source => source.FetchPackageContentsAsync(CancellationToken.None));
    }

    public Task InvalidateHolderAsync(Guid holderId)
    {
        return InvalidateAsync(LicenseCacheKeys.HolderEntitlements(holderId));
    }

    public Task InvalidateCatalogAsync()
    {
        return InvalidateAsync(LicenseCacheKeys.PackageContents);
    }

    private async Task InvalidateAsync(string key)
    {
        _memoryCache.Remove(MemoryKeyPrefix + key);
        _memoryCache.Remove(MissingKeyPrefix + key);

        if (_redisClient is null)
        {
            return;
        }

        try
        {
            await _redisClient.RemoveAsync(key);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Licence cache key {Key} could not be removed from Redis", key);
        }
    }

    private async Task<T?> GetOrLoadAsync<T>(string key, Func<ILicenseEntitlementSource, Task<T?>> fetch)
        where T : class
    {
        if (_memoryCache.TryGetValue(MemoryKeyPrefix + key, out T? cached) && cached is not null)
        {
            return cached;
        }

        if (_memoryCache.TryGetValue(MissingKeyPrefix + key, out _))
        {
            return null;
        }

        var created = new Lazy<Task<object?>>(() => LoadAsync(key, fetch), LazyThreadSafetyMode.ExecutionAndPublication);
        var lazy = _inFlight.GetOrAdd(key, created);

        return (T?)await lazy.Value;
    }

    private async Task<object?> LoadAsync<T>(string key, Func<ILicenseEntitlementSource, Task<T?>> fetch)
        where T : class
    {
        try
        {
            await Task.Yield();

            var value = await ReadRedisAsync<T>(key);

            if (value is null)
            {
                value = await FetchAsync(key, fetch);

                if (value is not null)
                {
                    await WriteRedisAsync(key, value, LicenseCacheKeys.RedisTtl);
                    await WriteLastKnownAsync(key, value);
                }
                else
                {
                    var lastKnown = await ReadLastKnownAsync<T>(key);

                    if (lastKnown is not null)
                    {
                        _logger.LogWarning("Licence data for {Key} could not be loaded; the last known value is used", key);

                        var stale = MarkStale(lastKnown);

                        _memoryCache.Set(MemoryKeyPrefix + key, stale, MissingTtl);

                        return stale;
                    }
                }
            }
            else
            {
                _memoryCache.Set(LastKnownMemoryKeyPrefix + key, value, LicenseCacheKeys.LastKnownTtl);
            }

            if (value is not null)
            {
                _memoryCache.Set(MemoryKeyPrefix + key, value, LicenseCacheKeys.MemoryTtl);
            }
            else
            {
                _memoryCache.Set(MissingKeyPrefix + key, true, MissingTtl);
            }

            return value;
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Licence data for {Key} could not be loaded", key);

            _memoryCache.Set(MissingKeyPrefix + key, true, MissingTtl);

            return null;
        }
        finally
        {
            _inFlight.TryRemove(key, out _);
        }
    }

    private async Task<T?> FetchAsync<T>(string key, Func<ILicenseEntitlementSource, Task<T?>> fetch)
        where T : class
    {
        try
        {
            using var scope = _serviceScopeFactory.CreateScope();

            var source = scope.ServiceProvider.GetRequiredService<ILicenseEntitlementSource>();

            return await fetch(source);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Licence data for {Key} could not be fetched from Subscription", key);

            return null;
        }
    }

    private async Task WriteLastKnownAsync<T>(string key, T value)
        where T : class
    {
        _memoryCache.Set(LastKnownMemoryKeyPrefix + key, value, LicenseCacheKeys.LastKnownTtl);

        await WriteRedisAsync(LicenseCacheKeys.LastKnown(key), value, LicenseCacheKeys.LastKnownTtl);
    }

    private async Task<T?> ReadLastKnownAsync<T>(string key)
        where T : class
    {
        if (_memoryCache.TryGetValue(LastKnownMemoryKeyPrefix + key, out T? cached) && cached is not null)
        {
            return cached;
        }

        return await ReadRedisAsync<T>(LicenseCacheKeys.LastKnown(key));
    }

    private static T MarkStale<T>(T value)
        where T : class
    {
        return value is HolderEntitlements entitlements ? (T)(object)entitlements.AsStale() : value;
    }

    private async Task<T?> ReadRedisAsync<T>(string key)
        where T : class
    {
        if (_redisClient is null)
        {
            return null;
        }

        try
        {
            var item = await _redisClient.GetAsync<T>(key);

            return item?.Value;
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Licence cache key {Key} could not be read from Redis", key);

            return null;
        }
    }

    private async Task WriteRedisAsync<T>(string key, T value, TimeSpan ttl)
    {
        if (_redisClient is null)
        {
            return;
        }

        try
        {
            await _redisClient.AddAsync(key, value, ttl);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Licence cache key {Key} could not be written to Redis", key);
        }
    }
}
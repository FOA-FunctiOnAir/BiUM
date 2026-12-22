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
                using var scope = _serviceScopeFactory.CreateScope();

                var source = scope.ServiceProvider.GetRequiredService<ILicenseEntitlementSource>();

                value = await fetch(source);

                if (value is not null)
                {
                    await WriteRedisAsync(key, value);
                }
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

    private async Task WriteRedisAsync<T>(string key, T value)
    {
        if (_redisClient is null)
        {
            return;
        }

        try
        {
            await _redisClient.AddAsync(key, value, LicenseCacheKeys.RedisTtl);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Licence cache key {Key} could not be written to Redis", key);
        }
    }
}
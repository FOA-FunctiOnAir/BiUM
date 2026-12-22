using BiUM.Core.Caching.Redis;
using BiUM.Core.Common.Configs;
using BiUM.Specialized.Services.RedisAdmin;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

namespace BiUM.Bolt.Services;

public sealed class BoltCacheOptions
{
    public List<string> KeepPatterns { get; } = [];
}

public sealed class BoltCacheCleaner
{
    private const int ScanLimit = 1_000_000;

    private readonly IServiceProvider _serviceProvider;
    private readonly BiAppOptions _biAppOptions;
    private readonly BoltCacheOptions _cacheOptions;
    private readonly ILogger<BoltCacheCleaner> _logger;

    public BoltCacheCleaner(
        IServiceProvider serviceProvider,
        IOptions<BiAppOptions> biAppOptions,
        IOptions<BoltCacheOptions> cacheOptions,
        ILogger<BoltCacheCleaner> logger)
    {
        _serviceProvider = serviceProvider;
        _biAppOptions = biAppOptions.Value;
        _cacheOptions = cacheOptions.Value;
        _logger = logger;
    }

    public async Task<long> ClearAsync()
    {
        if (_serviceProvider.GetService<IRedisClient>() is not IRedisKeyAdmin redis)
        {
            return 0;
        }

        try
        {
            var prefix = RedisKeyPattern.DomainPrefix(_biAppOptions.Domain);
            var keys = await redis.ScanKeysAsync($"{prefix}*", ScanLimit);
            var protectedPatterns = _serviceProvider.GetService<IOptions<RedisAdminOptions>>()?.Value.ProtectedPatterns ?? [];
            var toDelete = keys.Where(key => !RedisKeyPattern.IsMatchAny(key, _cacheOptions.KeepPatterns) && !RedisKeyPattern.IsMatchAny(key, protectedPatterns)).ToList();

            if (toDelete.Count == 0)
            {
                return 0;
            }

            var deleted = await redis.DeleteKeysAsync(toDelete);

            _logger.LogInformation(
                "Bolt cache clear removed {Deleted} of {Total} keys under {Prefix}* (kept {Kept}).",
                deleted,
                keys.Count,
                prefix,
                keys.Count - toDelete.Count);

            return deleted;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Bolt cache clear failed.");

            return 0;
        }
    }
}
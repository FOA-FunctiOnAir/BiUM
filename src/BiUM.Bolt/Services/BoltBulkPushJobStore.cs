using BiUM.Core.Caching.Redis;
using BiUM.Core.Common.Configs;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using System;
using System.Collections.Concurrent;
using System.Threading.Tasks;

namespace BiUM.Bolt.Services;

public sealed class BoltBulkPushJobStore
{
    public static readonly TimeSpan JobTimeToLive = TimeSpan.FromDays(1);

    private readonly IServiceProvider _serviceProvider;
    private readonly ILogger<BoltBulkPushJobStore> _logger;
    private readonly ConcurrentDictionary<Guid, BoltBulkPushJobDto> _jobs = new();
    private readonly string _keyPrefix;
    private readonly bool _useRedis;
    private Guid? _currentJobId;

    public BoltBulkPushJobStore(IServiceProvider serviceProvider, IOptions<BiAppOptions> biAppOptions, ILogger<BoltBulkPushJobStore> logger)
    {
        _serviceProvider = serviceProvider;
        _logger = logger;
        _keyPrefix = BuildKeyPrefix(biAppOptions.Value.Environment, biAppOptions.Value.Domain);
        _useRedis = serviceProvider.GetService<IServiceProviderIsService>()?.IsService(typeof(IRedisClient)) is true;
    }

    public static string BuildKeyPrefix(string? environment, string? domain)
    {
        return $"bium:bolt-push:{environment?.Trim().ToLowerInvariant()}:{domain?.Trim().ToLowerInvariant()}:";
    }

    public async Task SaveAsync(BoltBulkPushJobDto job, bool current)
    {
        _jobs[job.Id] = job;

        if (current)
        {
            _currentJobId = job.Id;
        }

        if (_serviceProvider.GetService<BoltStatusStore>() is { } statusStore)
        {
            await statusStore.SavePushAsync(job);
        }

        if (!_useRedis)
        {
            return;
        }

        try
        {
            var redisClient = _serviceProvider.GetRequiredService<IRedisClient>();

            await redisClient.AddAsync(_keyPrefix + job.Id.ToString("N"), job, JobTimeToLive);

            if (current)
            {
                await redisClient.AddAsync<Guid?>(_keyPrefix + "current", job.Id, JobTimeToLive);
            }
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Bolt bulk push job {JobId} could not be written to Redis.", job.Id);
        }
    }

    public async Task<BoltBulkPushJobDto?> GetAsync(Guid jobId)
    {
        if (_useRedis)
        {
            try
            {
                var redisClient = _serviceProvider.GetRequiredService<IRedisClient>();
                var cached = await redisClient.GetAsync<BoltBulkPushJobDto>(_keyPrefix + jobId.ToString("N"));

                if (cached.Value is not null)
                {
                    return cached.Value;
                }
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Bolt bulk push job {JobId} could not be read from Redis.", jobId);
            }
        }

        return _jobs.TryGetValue(jobId, out var job) ? job : null;
    }

    public async Task<BoltBulkPushJobDto?> GetCurrentAsync()
    {
        if (_useRedis)
        {
            try
            {
                var redisClient = _serviceProvider.GetRequiredService<IRedisClient>();
                var cached = await redisClient.GetAsync<Guid?>(_keyPrefix + "current");

                if (cached.Value is { } currentJobIdFromRedis)
                {
                    return await GetAsync(currentJobIdFromRedis);
                }
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Current Bolt bulk push job could not be read from Redis.");
            }
        }

        return _currentJobId is { } currentJobId ? await GetAsync(currentJobId) : null;
    }
}
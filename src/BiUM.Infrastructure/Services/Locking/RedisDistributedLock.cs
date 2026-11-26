using BiUM.Core.Caching.Redis;
using BiUM.Core.Common.Configs;
using BiUM.Core.Locking;
using Microsoft.Extensions.Logging;
using System;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;

namespace BiUM.Infrastructure.Services.Locking;

public sealed class RedisDistributedLock : DistributedLockBase
{
    public static readonly TimeSpan DefaultLeaseTime = TimeSpan.FromSeconds(30);
    public static readonly TimeSpan DefaultRenewInterval = TimeSpan.FromSeconds(10);
    public const int ConnectAttempts = 3;
    public static readonly TimeSpan ConnectRetryDelay = TimeSpan.FromSeconds(2);

    private readonly Func<IRedisClient> _redisClientFactory;
    private readonly ILogger<RedisDistributedLock> _logger;
    private readonly TimeSpan _leaseTime;
    private readonly TimeSpan _renewInterval;
    private readonly TimeSpan _retryDelay;

    public RedisDistributedLock(
        Func<IRedisClient> redisClientFactory,
        BiAppOptions biAppOptions,
        ILogger<RedisDistributedLock> logger)
        : this(redisClientFactory, biAppOptions, logger, DefaultLeaseTime, DefaultRenewInterval, ConnectRetryDelay)
    {
    }

    public RedisDistributedLock(
        Func<IRedisClient> redisClientFactory,
        BiAppOptions biAppOptions,
        ILogger<RedisDistributedLock> logger,
        TimeSpan leaseTime,
        TimeSpan renewInterval,
        TimeSpan retryDelay)
        : base(biAppOptions)
    {
        _redisClientFactory = redisClientFactory;
        _logger = logger;
        _leaseTime = leaseTime;
        _renewInterval = renewInterval;
        _retryDelay = retryDelay;
    }

    protected override async Task<IDistributedLockHandle?> TryAcquireCoreAsync(string key, CancellationToken cancellationToken)
    {
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                var redisClient = _redisClientFactory();
                var token = Guid.NewGuid().ToString("N");

                if (!await redisClient.AddIfNotExistsAsync(key, token, _leaseTime))
                {
                    return null;
                }

                var handle = new Handle(redisClient, key, token, _leaseTime, _renewInterval, _logger);

                handle.Start();

                return handle;
            }
            catch (Exception ex) when (ex is not OperationCanceledException && attempt < ConnectAttempts)
            {
                _logger.LogWarning(ex, "Redis lock '{Key}' could not be acquired (attempt {Attempt}/{Attempts}); retrying.", key, attempt, ConnectAttempts);

                await Task.Delay(_retryDelay, cancellationToken);
            }
        }
    }

    private sealed class Handle : IDistributedLockHandle
    {
        private readonly IRedisClient _redisClient;
        private readonly string _token;
        private readonly TimeSpan _leaseTime;
        private readonly TimeSpan _renewInterval;
        private readonly ILogger _logger;
        private readonly CancellationTokenSource _lost = new();
        private readonly CancellationTokenSource _stop = new();
        private Task _renewTask = Task.CompletedTask;
        private int _disposed;

        public Handle(IRedisClient redisClient, string key, string token, TimeSpan leaseTime, TimeSpan renewInterval, ILogger logger)
        {
            _redisClient = redisClient;
            Key = key;
            _token = token;
            _leaseTime = leaseTime;
            _renewInterval = renewInterval;
            _logger = logger;
        }

        public string Key { get; }

        public CancellationToken LockLost => _lost.Token;

        public void Start()
        {
            _renewTask = Task.Run(RenewLoopAsync);
        }

        public async ValueTask DisposeAsync()
        {
            if (Interlocked.Exchange(ref _disposed, 1) == 1)
            {
                return;
            }

            await _stop.CancelAsync();

            try
            {
                await _renewTask;
            }
            catch (OperationCanceledException)
            {
            }

            try
            {
                await _redisClient.RemoveIfEqualsAsync(Key, _token);
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Redis lock '{Key}' could not be released; it expires in {LeaseTime}.", Key, _leaseTime);
            }

            _stop.Dispose();
            _lost.Dispose();
        }

        private async Task RenewLoopAsync()
        {
            var lastRenewed = Stopwatch.GetTimestamp();

            using var timer = new PeriodicTimer(_renewInterval);

            try
            {
                while (await timer.WaitForNextTickAsync(_stop.Token))
                {
                    try
                    {
                        if (!await _redisClient.ReplaceIfEqualsAsync(Key, _token, _token, _leaseTime))
                        {
                            await MarkLostAsync(null);

                            return;
                        }

                        lastRenewed = Stopwatch.GetTimestamp();
                    }
                    catch (Exception ex) when (ex is not OperationCanceledException)
                    {
                        if (Stopwatch.GetElapsedTime(lastRenewed) >= _leaseTime)
                        {
                            await MarkLostAsync(ex);

                            return;
                        }

                        _logger.LogWarning(ex, "Redis lock '{Key}' could not be renewed; retrying.", Key);
                    }
                }
            }
            catch (OperationCanceledException)
            {
            }
        }

        private async Task MarkLostAsync(Exception? exception)
        {
            _logger.LogWarning(exception, "Redis lock '{Key}' was lost.", Key);

            await _lost.CancelAsync();
        }
    }
}
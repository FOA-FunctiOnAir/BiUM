using BiUM.Core.Common.Configs;
using BiUM.Core.Locking;
using System;
using System.Threading;
using System.Threading.Tasks;

namespace BiUM.Infrastructure.Services.Locking;

public abstract class DistributedLockBase : IDistributedLock
{
    public static readonly TimeSpan DefaultRetryInterval = TimeSpan.FromSeconds(1);

    public static readonly TimeSpan InitialRetryInterval = TimeSpan.FromMilliseconds(25);

    private readonly string _keyPrefix;

    protected DistributedLockBase(BiAppOptions biAppOptions)
    {
        _keyPrefix = BuildKeyPrefix(biAppOptions.Environment, biAppOptions.Domain);
    }

    public static string BuildKeyPrefix(string? environment, string? domain)
    {
        return $"bium:lock:{environment?.Trim().ToLowerInvariant()}:{domain?.Trim().ToLowerInvariant()}:";
    }

    public Task<IDistributedLockHandle?> TryAcquireAsync(string name, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);

        return TryAcquireCoreAsync(_keyPrefix + name.Trim().ToLowerInvariant(), cancellationToken);
    }

    public async Task<IDistributedLockHandle?> AcquireAsync(string name, TimeSpan timeout, CancellationToken cancellationToken = default)
    {
        var deadline = DateTime.UtcNow + timeout;
        var attempt = 0;

        while (true)
        {
            var handle = await TryAcquireAsync(name, cancellationToken);

            if (handle is not null)
            {
                return handle;
            }

            var remaining = deadline - DateTime.UtcNow;

            if (remaining <= TimeSpan.Zero)
            {
                return null;
            }

            var delay = GetRetryDelay(attempt++);

            await Task.Delay(delay < remaining ? delay : remaining, cancellationToken);
        }
    }

    public static TimeSpan GetRetryDelay(int attempt)
    {
        var exponent = Math.Min(Math.Max(attempt, 0), 10);
        var baseMs = Math.Min(InitialRetryInterval.TotalMilliseconds * Math.Pow(2, exponent), DefaultRetryInterval.TotalMilliseconds);
        var jitteredMs = baseMs / 2 + Random.Shared.NextDouble() * baseMs / 2;

        return TimeSpan.FromMilliseconds(jitteredMs);
    }

    protected abstract Task<IDistributedLockHandle?> TryAcquireCoreAsync(string key, CancellationToken cancellationToken);
}
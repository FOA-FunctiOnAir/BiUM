using BiUM.Core.Common.Configs;
using BiUM.Core.Locking;
using System;
using System.Threading;
using System.Threading.Tasks;

namespace BiUM.Infrastructure.Services.Locking;

public abstract class DistributedLockBase : IDistributedLock
{
    public static readonly TimeSpan DefaultRetryInterval = TimeSpan.FromSeconds(1);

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

        while (true)
        {
            var handle = await TryAcquireAsync(name, cancellationToken);

            if (handle is not null)
            {
                return handle;
            }

            if (DateTime.UtcNow >= deadline)
            {
                return null;
            }

            await Task.Delay(DefaultRetryInterval, cancellationToken);
        }
    }

    protected abstract Task<IDistributedLockHandle?> TryAcquireCoreAsync(string key, CancellationToken cancellationToken);
}
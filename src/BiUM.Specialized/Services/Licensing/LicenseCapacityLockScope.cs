using BiUM.Core.Locking;
using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace BiUM.Specialized.Services.Licensing;

public sealed class LicenseCapacityLockScope : IAsyncDisposable, IDisposable
{
    public static readonly TimeSpan Timeout = TimeSpan.FromSeconds(30);

    private readonly IDistributedLock? _distributedLock;
    private readonly Dictionary<string, IDistributedLockHandle> _handles = new(StringComparer.Ordinal);
    private readonly SemaphoreSlim _gate = new(1, 1);

    public LicenseCapacityLockScope(IDistributedLock? distributedLock = null)
    {
        _distributedLock = distributedLock;
    }

    public static string GetLockName(Guid holderId, string featureCode)
    {
        return $"license-capacity:{holderId}:{featureCode}";
    }

    public bool IsHeld(string name)
    {
        return _handles.ContainsKey(name);
    }

    public async Task EnsureAsync(string name, CancellationToken cancellationToken)
    {
        if (_distributedLock is null)
        {
            return;
        }

        await _gate.WaitAsync(cancellationToken);

        try
        {
            if (_handles.ContainsKey(name))
            {
                return;
            }

            var handle = await _distributedLock.AcquireAsync(name, Timeout, cancellationToken)
                ?? throw new TimeoutException($"Distributed lock '{name}' could not be acquired within {Timeout}.");

            _handles[name] = handle;
        }
        finally
        {
            _gate.Release();
        }
    }

    public async ValueTask DisposeAsync()
    {
        foreach (var handle in _handles.Values)
        {
            await handle.DisposeAsync();
        }

        _handles.Clear();
        _gate.Dispose();
    }

    public void Dispose()
    {
        DisposeAsync().AsTask().GetAwaiter().GetResult();
    }
}
using BiUM.Core.Common.Configs;
using BiUM.Core.Locking;
using System.Collections.Concurrent;
using System.Threading;
using System.Threading.Tasks;

namespace BiUM.Infrastructure.Services.Locking;

public sealed class InProcessDistributedLock : DistributedLockBase
{
    private static readonly ConcurrentDictionary<string, SemaphoreSlim> Semaphores = new();

    public InProcessDistributedLock(BiAppOptions biAppOptions) : base(biAppOptions)
    {
    }

    protected override async Task<IDistributedLockHandle?> TryAcquireCoreAsync(string key, CancellationToken cancellationToken)
    {
        var semaphore = Semaphores.GetOrAdd(key, static _ => new SemaphoreSlim(1, 1));

        if (!await semaphore.WaitAsync(0, cancellationToken))
        {
            return null;
        }

        return new Handle(key, semaphore);
    }

    private sealed class Handle : IDistributedLockHandle
    {
        private readonly SemaphoreSlim _semaphore;
        private int _disposed;

        public Handle(string key, SemaphoreSlim semaphore)
        {
            Key = key;
            _semaphore = semaphore;
        }

        public string Key { get; }

        public CancellationToken LockLost => CancellationToken.None;

        public ValueTask DisposeAsync()
        {
            if (Interlocked.Exchange(ref _disposed, 1) == 0)
            {
                _semaphore.Release();
            }

            return ValueTask.CompletedTask;
        }
    }
}
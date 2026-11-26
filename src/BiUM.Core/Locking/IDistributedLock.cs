using System;
using System.Threading;
using System.Threading.Tasks;

namespace BiUM.Core.Locking;

public interface IDistributedLock
{
    Task<IDistributedLockHandle?> TryAcquireAsync(string name, CancellationToken cancellationToken = default);

    Task<IDistributedLockHandle?> AcquireAsync(string name, TimeSpan timeout, CancellationToken cancellationToken = default);
}
using System;
using System.Threading;

namespace BiUM.Core.Locking;

public interface IDistributedLockHandle : IAsyncDisposable
{
    string Key { get; }

    CancellationToken LockLost { get; }
}
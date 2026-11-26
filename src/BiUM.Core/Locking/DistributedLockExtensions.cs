using System;
using System.Threading;
using System.Threading.Tasks;

namespace BiUM.Core.Locking;

public static class DistributedLockExtensions
{
    public static async Task RunExclusiveAsync(
        this IDistributedLock? distributedLock,
        string name,
        TimeSpan timeout,
        Func<Task> action,
        CancellationToken cancellationToken = default)
    {
        if (distributedLock is null)
        {
            await action();

            return;
        }

        var handle = await distributedLock.AcquireAsync(name, timeout, cancellationToken)
            ?? throw new TimeoutException($"Distributed lock '{name}' could not be acquired within {timeout}.");

        await using (handle)
        {
            await action();
        }
    }
}
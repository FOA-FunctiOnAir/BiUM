using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace BiUM.Core.Compensation;

public interface ICompensationCommitHook<TEntity>
    where TEntity : class
{
    Task OnCommittingAsync(IReadOnlyList<CompensationHookEntry<TEntity>> entries, CancellationToken cancellationToken);

    Task OnRollingBackAsync(IReadOnlyList<CompensationHookEntry<TEntity>> entries, CancellationToken cancellationToken);
}

public sealed record CompensationHookEntry<TEntity>(TEntity Entity, CompensationSnapshotOperationType OperationType)
    where TEntity : class;
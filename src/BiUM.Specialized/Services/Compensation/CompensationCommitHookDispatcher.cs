using BiUM.Core.Compensation;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace BiUM.Specialized.Services.Compensation;

public interface ICompensationCommitHookDispatcher
{
    Type EntityType { get; }

    Task CommitAsync(IReadOnlyList<(object Entity, CompensationSnapshotOperationType OperationType)> entries, CancellationToken cancellationToken);

    Task RollbackAsync(IReadOnlyList<(object Entity, CompensationSnapshotOperationType OperationType)> entries, CancellationToken cancellationToken);
}

internal sealed class CompensationCommitHookDispatcher<TEntity> : ICompensationCommitHookDispatcher
    where TEntity : class
{
    private readonly IEnumerable<ICompensationCommitHook<TEntity>> _hooks;

    public CompensationCommitHookDispatcher(IEnumerable<ICompensationCommitHook<TEntity>> hooks)
    {
        _hooks = hooks;
    }

    public Type EntityType => typeof(TEntity);

    public async Task CommitAsync(IReadOnlyList<(object Entity, CompensationSnapshotOperationType OperationType)> entries, CancellationToken cancellationToken)
    {
        var typed = ToTyped(entries);

        if (typed.Count == 0)
        {
            return;
        }

        foreach (var hook in _hooks)
        {
            await hook.OnCommittingAsync(typed, cancellationToken);
        }
    }

    public async Task RollbackAsync(IReadOnlyList<(object Entity, CompensationSnapshotOperationType OperationType)> entries, CancellationToken cancellationToken)
    {
        var typed = ToTyped(entries);

        if (typed.Count == 0)
        {
            return;
        }

        foreach (var hook in _hooks)
        {
            await hook.OnRollingBackAsync(typed, cancellationToken);
        }
    }

    private static List<CompensationHookEntry<TEntity>> ToTyped(IReadOnlyList<(object Entity, CompensationSnapshotOperationType OperationType)> entries)
    {
        return entries
            .Where(e => e.Entity is TEntity)
            .Select(e => new CompensationHookEntry<TEntity>((TEntity)e.Entity, e.OperationType))
            .ToList();
    }
}
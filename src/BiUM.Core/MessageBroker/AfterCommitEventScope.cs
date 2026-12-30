using BiUM.Contract.Models;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace BiUM.Core.MessageBroker;

public sealed class AfterCommitEventScope
{
    private static readonly AsyncLocal<AfterCommitEventScope?> Ambient = new();

    private readonly List<AfterCommitEvent> _events = [];
    private readonly List<Func<Task>> _actions = [];
    private readonly Dictionary<Type, object> _states = [];

    private AfterCommitEventScope()
    {
    }

    public static AfterCommitEventScope? Current => Ambient.Value;

    public static AfterCommitEventScope? BeginOwned()
    {
        if (Ambient.Value is not null)
        {
            return null;
        }

        var scope = new AfterCommitEventScope();

        Ambient.Value = scope;

        return scope;
    }

    public void Enqueue(IBaseEvent message, CorrelationContext? correlationContext = null)
    {
        lock (_events)
        {
            _events.Add(new AfterCommitEvent(message, correlationContext));
        }
    }

    public static Task RunAfterCommitAsync(Func<Task> action)
    {
        var scope = Current;

        if (scope is null)
        {
            return action();
        }

        scope.EnqueueAction(action);

        return Task.CompletedTask;
    }

    public void EnqueueAction(Func<Task> action)
    {
        lock (_events)
        {
            _actions.Add(action);
        }
    }

    public IReadOnlyList<Func<Task>> DrainActions()
    {
        lock (_events)
        {
            var actions = _actions.ToArray();

            _actions.Clear();

            return actions;
        }
    }

    public T GetOrAddState<T>(Func<T> factory)
        where T : class
    {
        lock (_events)
        {
            if (_states.TryGetValue(typeof(T), out var state))
            {
                return (T)state;
            }

            var created = factory();

            _states[typeof(T)] = created;

            return created;
        }
    }

    public IReadOnlyList<IBaseEvent> Drain()
    {
        return DrainWithContext().Select(x => x.Message).ToArray();
    }

    public IReadOnlyList<AfterCommitEvent> DrainWithContext()
    {
        lock (_events)
        {
            var events = _events.ToArray();

            _events.Clear();
            _states.Clear();

            return events;
        }
    }

    public void Discard()
    {
        lock (_events)
        {
            _events.Clear();
            _actions.Clear();
            _states.Clear();
        }
    }

    public void End()
    {
        if (ReferenceEquals(Ambient.Value, this))
        {
            Ambient.Value = null;
        }
    }
}
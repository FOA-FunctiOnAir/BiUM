using BiUM.Core.MessageBroker;
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;

namespace BiUM.Infrastructure.Services.MessageBroker.RabbitMQ;

internal sealed class RabbitMQBatchInvoker
{
    private static readonly ConcurrentDictionary<Type, RabbitMQBatchInvoker> Cache = new();

    private static readonly MethodInfo InvokeTypedMethod =
        typeof(RabbitMQBatchInvoker).GetMethod(nameof(InvokeTypedAsync), BindingFlags.NonPublic | BindingFlags.Static)!;

    private readonly Func<object, IReadOnlyList<RabbitMQBatchItem>, CancellationToken, Task> _invoke;

    private RabbitMQBatchInvoker(Func<object, IReadOnlyList<RabbitMQBatchItem>, CancellationToken, Task> invoke)
    {
        _invoke = invoke;
    }

    public static RabbitMQBatchInvoker Get(Type eventType)
    {
        return Cache.GetOrAdd(
            eventType,
            static type => new RabbitMQBatchInvoker(
                InvokeTypedMethod
                    .MakeGenericMethod(type)
                    .CreateDelegate<Func<object, IReadOnlyList<RabbitMQBatchItem>, CancellationToken, Task>>()));
    }

    public Task InvokeAsync(object handler, IReadOnlyList<RabbitMQBatchItem> items, CancellationToken cancellationToken)
    {
        return _invoke(handler, items, cancellationToken);
    }

    private static Task InvokeTypedAsync<TEvent>(object handler, IReadOnlyList<RabbitMQBatchItem> items, CancellationToken cancellationToken)
        where TEvent : IBaseEvent
    {
        var envelopes = new List<EventEnvelope<TEvent>>(items.Count);

        foreach (var item in items)
        {
            envelopes.Add(new EventEnvelope<TEvent>((TEvent)item.Message, item.CorrelationContext));
        }

        return ((IBatchEventHandler<TEvent>)handler).HandleAsync(envelopes, cancellationToken);
    }
}
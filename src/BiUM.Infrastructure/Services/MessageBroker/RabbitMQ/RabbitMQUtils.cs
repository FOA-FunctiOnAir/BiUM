using BiUM.Core.MessageBroker;
using BiUM.Core.MessageBroker.EntityEvents;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;

namespace BiUM.Infrastructure.Services.MessageBroker.RabbitMQ;

public static class RabbitMQUtils
{
    private static readonly Type EventHandlerType = typeof(IEventHandler<>);
    private static readonly Type BatchEventHandlerType = typeof(IBatchEventHandler<>);

    private static readonly (Type HandlerInterface, EntityEventKinds Kind)[] EntityHandlerInterfaces =
    [
        (typeof(IEntityCreatedHandler<>), EntityEventKinds.Created),
        (typeof(IEntityUpdatedHandler<>), EntityEventKinds.Updated),
        (typeof(IEntityDeletedHandler<>), EntityEventKinds.Deleted)
    ];

    private static readonly Lazy<IReadOnlyList<Type>> _allTypes
        = new(() => [.. AppDomain.CurrentDomain.GetAssemblies().SelectMany(SafeGetTypes).Where(t => t is { IsAbstract: false, IsInterface: false })], isThreadSafe: true);

    private static readonly Lazy<IReadOnlyList<(Type Implementation, Type Interface, Type Event)>> _allHandlers
        = new(BuildHandlerList, isThreadSafe: true);

    private static readonly Lazy<IReadOnlyList<EntityEventSubscription>> _allEntityEventSubscriptions
        = new(BuildEntityEventSubscriptions, isThreadSafe: true);

    public static IEnumerable<(Type Implementation, Type Interface, Type Event)> GetAllHandlers()
        => _allHandlers.Value;

    public static IEnumerable<EntityEventSubscription> GetAllEntityEventSubscriptions()
        => _allEntityEventSubscriptions.Value;

    public static bool IsBatchHandlerInterface(Type handlerType)
    {
        return handlerType.IsGenericType && handlerType.GetGenericTypeDefinition() == BatchEventHandlerType;
    }

    public static IReadOnlyList<(Type Implementation, Type Interface, Type Event)> GetConsumableHandlers(
        IEnumerable<(Type Implementation, Type Interface, Type Event)> handlers)
    {
        var list = handlers.ToList();

        var batchEvents = list
            .Where(x => IsBatchHandlerInterface(x.Interface))
            .Select(x => x.Event)
            .ToHashSet();

        return list
            .Where(x => IsBatchHandlerInterface(x.Interface) || !batchEvents.Contains(x.Event))
            .ToList();
    }

    private static IReadOnlyList<(Type Implementation, Type Interface, Type Event)> BuildHandlerList()
    {
        return _allTypes.Value
            .SelectMany(t => t.GetInterfaces()
                .Where(i =>
                    i.IsGenericType &&
                    (i.GetGenericTypeDefinition() == EventHandlerType || i.GetGenericTypeDefinition() == BatchEventHandlerType))
                .Select(i => (t, i, i.GenericTypeArguments[0])))
            .ToList();
    }

    private static IReadOnlyList<EntityEventSubscription> BuildEntityEventSubscriptions()
    {
        var subscriptions = new List<EntityEventSubscription>();

        foreach (var implementation in _allTypes.Value)
        {
            if (implementation.IsGenericTypeDefinition)
            {
                continue;
            }

            foreach (var @interface in implementation.GetInterfaces())
            {
                if (!@interface.IsGenericType)
                {
                    continue;
                }

                var definition = @interface.GetGenericTypeDefinition();

                var match = EntityHandlerInterfaces.FirstOrDefault(x => x.HandlerInterface == definition);

                if (match.HandlerInterface is null)
                {
                    continue;
                }

                var modelType = @interface.GenericTypeArguments[0];

                var source = modelType.GetCustomAttribute<EntityEventSourceAttribute>()
                    ?? throw new InvalidOperationException(
                        $"Entity event model {modelType.FullName} used by {implementation.FullName} must declare [EntityEventSource(domain, entity)].");

                subscriptions.Add(new EntityEventSubscription(
                    source.Domain,
                    source.Entity,
                    match.Kind,
                    modelType,
                    @interface,
                    implementation,
                    source.ConsumerConcurrency));
            }
        }

        return subscriptions;
    }

    private static IEnumerable<Type> SafeGetTypes(Assembly assembly)
    {
        try
        {
            return assembly.GetTypes();
        }
        catch (ReflectionTypeLoadException ex)
        {
            return ex.Types.Where(t => t is not null).Select(t => t!);
        }
    }
}
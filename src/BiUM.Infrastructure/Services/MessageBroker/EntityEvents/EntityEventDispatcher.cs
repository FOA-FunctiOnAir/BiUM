using BiUM.Core.MessageBroker.EntityEvents;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading;
using System.Threading.Tasks;

namespace BiUM.Infrastructure.Services.MessageBroker.EntityEvents;

public static class EntityEventDispatcher
{
    private static readonly JsonSerializerOptions ModelSerializerOptions = new(JsonSerializerDefaults.Web)
    {
        PropertyNameCaseInsensitive = true,
        NumberHandling = JsonNumberHandling.AllowReadingFromString,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Skip
    };

    private static readonly ConcurrentDictionary<Type, Func<IServiceProvider, EntityEventSubscription, EntityEvent, ILogger, CancellationToken, Task>> DispatchCache = new();

    private static readonly ConcurrentDictionary<(Type ModelType, string Property), bool> ReportedMissingFields = new();

    private static readonly MethodInfo DispatchCoreMethod = typeof(EntityEventDispatcher).GetMethod(nameof(DispatchCoreAsync), BindingFlags.NonPublic | BindingFlags.Static)!;

    public static Task DispatchAsync(
        IServiceProvider serviceProvider,
        EntityEventSubscription subscription,
        EntityEvent entityEvent,
        ILogger logger,
        CancellationToken cancellationToken)
    {
        var dispatch = DispatchCache.GetOrAdd(subscription.ModelType, static modelType =>
            DispatchCoreMethod.MakeGenericMethod(modelType)
                .CreateDelegate<Func<IServiceProvider, EntityEventSubscription, EntityEvent, ILogger, CancellationToken, Task>>());

        return dispatch(serviceProvider, subscription, entityEvent, logger, cancellationToken);
    }

    public static EntityEventContext<TModel> CreateContext<TModel>(EntityEvent entityEvent, ILogger? logger = null)
        where TModel : class, new()
    {
        var fields = ParseFields(entityEvent.Fields);

        ReportMissingFields<TModel>(fields, logger);

        var model = string.IsNullOrWhiteSpace(entityEvent.Fields)
            ? new TModel()
            : JsonSerializer.Deserialize<TModel>(entityEvent.Fields, ModelSerializerOptions) ?? new TModel();

        return new EntityEventContext<TModel>(entityEvent, model, fields);
    }

    private static async Task DispatchCoreAsync<TModel>(
        IServiceProvider serviceProvider,
        EntityEventSubscription subscription,
        EntityEvent entityEvent,
        ILogger logger,
        CancellationToken cancellationToken)
        where TModel : class, new()
    {
        var context = CreateContext<TModel>(entityEvent, logger);

        var handler = serviceProvider.GetRequiredService(subscription.HandlerImplementationType);

        switch (entityEvent.Kind)
        {
            case EntityEventKinds.Created when handler is IEntityCreatedHandler<TModel> createdHandler:
                await createdHandler.CreatedAsync(context, cancellationToken);

                break;
            case EntityEventKinds.Updated when handler is IEntityUpdatedHandler<TModel> updatedHandler:
                await updatedHandler.UpdatedAsync(context, cancellationToken);

                break;
            case EntityEventKinds.Deleted when handler is IEntityDeletedHandler<TModel> deletedHandler:
                await deletedHandler.DeletedAsync(context, cancellationToken);

                break;
            default:
                logger.LogWarning(
                    "Entity event {Domain}.{Entity}.{Kind} has no matching handler on {Handler}",
                    entityEvent.Domain,
                    entityEvent.Entity,
                    entityEvent.Kind,
                    subscription.HandlerImplementationType.Name);

                break;
        }
    }

    private static Dictionary<string, JsonElement> ParseFields(string? json)
    {
        var fields = new Dictionary<string, JsonElement>(StringComparer.OrdinalIgnoreCase);

        if (string.IsNullOrWhiteSpace(json))
        {
            return fields;
        }

        using var document = JsonDocument.Parse(json);

        if (document.RootElement.ValueKind != JsonValueKind.Object)
        {
            return fields;
        }

        foreach (var property in document.RootElement.EnumerateObject())
        {
            fields[property.Name] = property.Value.Clone();
        }

        return fields;
    }

    private static void ReportMissingFields<TModel>(IReadOnlyDictionary<string, JsonElement> fields, ILogger? logger)
    {
        if (logger is null)
        {
            return;
        }

        var modelProperties = typeof(TModel)
            .GetProperties(BindingFlags.Public | BindingFlags.Instance)
            .Where(p => p.CanWrite);

        foreach (var property in modelProperties)
        {
            if (fields.ContainsKey(property.Name))
            {
                continue;
            }

            if (ReportedMissingFields.TryAdd((typeof(TModel), property.Name), true))
            {
                logger.LogWarning(
                    "Entity event model {Model} property {Property} is not present in the received event fields",
                    typeof(TModel).Name,
                    property.Name);
            }
        }
    }
}
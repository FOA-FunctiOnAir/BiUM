using BiUM.Contract.Models;
using RabbitMQ.Client;
using System;

namespace BiUM.Infrastructure.Services.MessageBroker.RabbitMQ;

internal sealed record RabbitMQBatchItem(
    ulong DeliveryTag,
    IReadOnlyBasicProperties Properties,
    ReadOnlyMemory<byte> Body,
    object Message,
    CorrelationContext CorrelationContext);
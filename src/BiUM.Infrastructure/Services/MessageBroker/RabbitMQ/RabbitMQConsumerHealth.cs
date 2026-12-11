using System;

namespace BiUM.Infrastructure.Services.MessageBroker.RabbitMQ;

internal readonly record struct RabbitMQConsumerHealth(int Total, int Inactive, DateTimeOffset? OldestInactiveSince);
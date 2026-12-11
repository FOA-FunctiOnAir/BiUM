using System;
using System.Threading;
using System.Threading.Tasks;

namespace BiUM.Infrastructure.Services.MessageBroker.RabbitMQ;

internal sealed class RabbitMQConsumerRegistration
{
    public RabbitMQConsumerRegistration(string key, Func<CancellationToken, Task<RabbitMQConsumerSession>> startAsync)
    {
        Key = key;
        StartAsync = startAsync;
    }

    public string Key { get; }

    public Func<CancellationToken, Task<RabbitMQConsumerSession>> StartAsync { get; }

    public SemaphoreSlim Gate { get; } = new(1, 1);

    public RabbitMQConsumerSession? Session { get; set; }

    public DateTimeOffset? InactiveSince { get; set; }

    public DateTimeOffset NextAttemptAt { get; set; } = DateTimeOffset.MinValue;

    public int FailureCount { get; set; }

    public bool IsActive => Session?.IsActive == true;
}
using BiUM.Core.Authorization;
using BiUM.Core.MessageBroker;
using BiUM.Core.MessageBroker.RabbitMQ;
using Microsoft.Extensions.Logging;
using System;
using System.Threading;
using System.Threading.Tasks;

namespace BiUM.Specialized.Database;

public static class AfterCommitEventDispatcher
{
    public static async Task FlushAsync(
        AfterCommitEventScope? scope,
        IRabbitMQClient? rabbitMQClient,
        ILogger logger,
        ICorrelationContextAccessor? correlationContextAccessor = null)
    {
        if (scope is null)
        {
            return;
        }

        var events = scope.DrainWithContext();

        if (rabbitMQClient is not null)
        {
            foreach (var item in events)
            {
                try
                {
                    if (item.CorrelationContext is not null && correlationContextAccessor is not null)
                    {
                        using (correlationContextAccessor.BeginScope(item.CorrelationContext))
                        {
                            await rabbitMQClient.PublishAsync(item.Message, CancellationToken.None);
                        }
                    }
                    else
                    {
                        await rabbitMQClient.PublishAsync(item.Message, CancellationToken.None);
                    }
                }
                catch (Exception ex)
                {
                    logger.LogError(ex, "After-commit publish failed for {MessageType}", item.Message.GetType().Name);
                }
            }
        }

        foreach (var action in scope.DrainActions())
        {
            try
            {
                await action();
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "After-commit action failed.");
            }
        }
    }
}
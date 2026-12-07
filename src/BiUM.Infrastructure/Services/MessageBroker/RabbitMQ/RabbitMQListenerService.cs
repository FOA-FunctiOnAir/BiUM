using BiUM.Core.Common.Configs;
using BiUM.Core.MessageBroker.Events;
using BiUM.Core.MessageBroker.RabbitMQ;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using System;
using System.Threading;
using System.Threading.Tasks;

namespace BiUM.Infrastructure.Services.MessageBroker.RabbitMQ;

internal sealed class RabbitMQListenerService : BackgroundService
{
    private readonly IOptionsMonitor<RabbitMqOptions> _rabbitMqOptionsMonitor;
    private readonly IRabbitMQClient _rabbitMqClient;
    private readonly BiAppOptions _biAppOptions;
    private readonly ILogger<RabbitMQListenerService> _logger;

    public RabbitMQListenerService(
        IRabbitMQClient rabbitMqClient,
        IOptionsMonitor<RabbitMqOptions> rabbitMqOptionsMonitor,
        IOptions<BiAppOptions> biAppOptions,
        ILogger<RabbitMQListenerService> logger)
    {
        _rabbitMqClient = rabbitMqClient;
        _rabbitMqOptionsMonitor = rabbitMqOptionsMonitor;
        _biAppOptions = biAppOptions.Value;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken cancellationToken)
    {
        if (!_rabbitMqOptionsMonitor.Get(RabbitMqOptions.DefaultClientKey).Enable)
        {
            return;
        }

        foreach (var (_, @interface, @event) in RabbitMQUtils.GetAllHandlers())
        {
            if (cancellationToken.IsCancellationRequested)
            {
                break;
            }

            if (@event == typeof(CompensationSessionFinalizedEvent) && !_biAppOptions.UseCompensation)
            {
                continue;
            }

            try
            {
                await _rabbitMqClient.StartConsumingAsync(@event, @interface, cancellationToken);

                _logger.LogInformation("Started consuming events for {EventType}", @event.Name);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Failed to start consuming events for {EventType}", @event.Name);
            }
        }

        foreach (var subscription in RabbitMQUtils.GetAllEntityEventSubscriptions())
        {
            if (cancellationToken.IsCancellationRequested)
            {
                break;
            }

            try
            {
                await _rabbitMqClient.StartConsumingEntityEventsAsync(subscription, cancellationToken);

                _logger.LogInformation(
                    "Started consuming entity events {Domain}.{Entity}.{Kind}",
                    subscription.SourceDomain,
                    subscription.Entity,
                    subscription.Kind);
            }
            catch (Exception ex)
            {
                _logger.LogError(
                    ex,
                    "Failed to start consuming entity events {Domain}.{Entity}.{Kind}",
                    subscription.SourceDomain,
                    subscription.Entity,
                    subscription.Kind);
            }
        }

        try
        {
            await Task.Delay(Timeout.Infinite, cancellationToken);
        }
        catch (OperationCanceledException)
        {
            _logger.LogInformation("RabbitMQListenerService cancellation requested");
        }
    }

    public override async Task StopAsync(CancellationToken cancellationToken)
    {
        _logger.LogInformation("Stopping RabbitMQListenerService...");

        await base.StopAsync(cancellationToken);

        _logger.LogInformation("RabbitMQListenerService stopped");
    }
}
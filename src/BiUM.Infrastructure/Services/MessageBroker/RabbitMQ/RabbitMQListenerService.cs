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
        var options = _rabbitMqOptionsMonitor.Get(RabbitMqOptions.DefaultClientKey);

        if (!options.Enable)
        {
            return;
        }

        foreach (var (_, @interface, @event) in RabbitMQUtils.GetConsumableHandlers(RabbitMQUtils.GetAllHandlers()))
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
            catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
            {
                _logger.LogError(ex, "Failed to start consuming events for {EventType}; the consumer supervisor will retry", @event.Name);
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
            catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
            {
                _logger.LogError(
                    ex,
                    "Failed to start consuming entity events {Domain}.{Entity}.{Kind}; the consumer supervisor will retry",
                    subscription.SourceDomain,
                    subscription.Entity,
                    subscription.Kind);
            }
        }

        await SuperviseAsync(options, cancellationToken);
    }

    private async Task SuperviseAsync(RabbitMqOptions options, CancellationToken cancellationToken)
    {
        if (_rabbitMqClient is not IRabbitMQConsumerSupervisor supervisor)
        {
            await WaitUntilStoppedAsync(cancellationToken);

            return;
        }

        var interval = TimeSpan.FromSeconds(Math.Max(1, options.NetworkRecoveryIntervalSeconds));

        using var timer = new PeriodicTimer(interval);

        try
        {
            while (await timer.WaitForNextTickAsync(cancellationToken))
            {
                try
                {
                    await supervisor.EnsureConsumersAsync(cancellationToken);
                }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                {
                    break;
                }
                catch (Exception ex)
                {
                    _logger.LogError(ex, "RabbitMQ consumer supervision failed");
                }
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
        }

        _logger.LogInformation("RabbitMQListenerService cancellation requested");
    }

    private async Task WaitUntilStoppedAsync(CancellationToken cancellationToken)
    {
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
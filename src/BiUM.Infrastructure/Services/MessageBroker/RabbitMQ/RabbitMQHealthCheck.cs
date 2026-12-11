using BiUM.Core.Common.Configs;
using BiUM.Core.MessageBroker.RabbitMQ;
using BiUM.Infrastructure.Common.Services;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Options;
using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace BiUM.Infrastructure.Services.MessageBroker.RabbitMQ;

internal class RabbitMQHealthCheck : IHealthCheck
{
    private readonly IOptionsMonitor<RabbitMqOptions> _optionsMonitor;
    private readonly RabbitMQConnectionProvider _connectionProvider;
    private readonly IDateTimeService _dateTimeService;
    private readonly IRabbitMQClient? _client;

    public RabbitMQHealthCheck(
        RabbitMQConnectionProvider connectionProvider,
        IOptionsMonitor<RabbitMqOptions> optionsMonitor,
        IDateTimeService dateTimeService,
        IRabbitMQClient? client = null)
    {
        _optionsMonitor = optionsMonitor;
        _connectionProvider = connectionProvider;
        _dateTimeService = dateTimeService;
        _client = client;
    }

    public Task<HealthCheckResult> CheckHealthAsync(
        HealthCheckContext context,
        CancellationToken cancellationToken = default)
    {
        var options = _optionsMonitor.Get(RabbitMqOptions.DefaultClientKey);

        if (!options.Enable)
        {
            return Task.FromResult(HealthCheckResult.Healthy("RabbitMQ is disabled"));
        }

        if (_client is null)
        {
            return Task.FromResult(HealthCheckResult.Unhealthy("RabbitMQ client is not registered"));
        }

        if (_client is not IRabbitMQConsumerSupervisor supervisor)
        {
            return Task.FromResult(HealthCheckResult.Healthy("RabbitMQ client does not report consumer state"));
        }

        var health = supervisor.GetConsumerHealth();

        var data = new Dictionary<string, object>
        {
            ["consumers"] = health.Total,
            ["inactiveConsumers"] = health.Inactive,
            ["consumerConnectionOpen"] = _connectionProvider.IsConsumerConnectionOpen,
            ["publisherConnectionOpen"] = _connectionProvider.IsPublisherConnectionOpen
        };

        if (_connectionProvider.PublisherBlockedReason is { } blockedReason)
        {
            data["publisherBlockedReason"] = blockedReason;
        }

        if (health.Inactive == 0)
        {
            return Task.FromResult(_connectionProvider.PublisherBlockedReason is null
                ? HealthCheckResult.Healthy("RabbitMQ consumers are active", data)
                : HealthCheckResult.Degraded("RabbitMQ publisher connection is blocked by the broker", data: data));
        }

        var inactiveFor = _dateTimeService.OffsetNow - (health.OldestInactiveSince ?? _dateTimeService.OffsetNow);

        data["inactiveSeconds"] = (int)inactiveFor.TotalSeconds;

        if (inactiveFor >= TimeSpan.FromSeconds(Math.Max(1, options.ConsumerUnhealthyAfterSeconds)))
        {
            return Task.FromResult(HealthCheckResult.Unhealthy($"{health.Inactive} RabbitMQ consumer(s) could not be restored", data: data));
        }

        return Task.FromResult(HealthCheckResult.Degraded($"{health.Inactive} RabbitMQ consumer(s) are being restored", data: data));
    }
}
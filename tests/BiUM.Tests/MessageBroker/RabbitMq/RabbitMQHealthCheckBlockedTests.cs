using BiUM.Core.Common.Configs;
using BiUM.Core.MessageBroker;
using BiUM.Infrastructure.Services.MessageBroker.RabbitMQ;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using RabbitMQ.Client.Events;
using Xunit;

namespace BiUM.Tests.MessageBroker.RabbitMq;

public sealed class RabbitMQHealthCheckBlockedTests
{
    [Fact]
    public async Task CheckHealthAsync_ShouldBeDegradedWhilePublisherConnectionIsBlocked()
    {
        var harness = new RabbitMQTestHarness();

        await harness.Client.StartConsumingAsync(typeof(SupervisorTestEvent), typeof(IEventHandler<SupervisorTestEvent>), CancellationToken.None);
        await harness.ConnectionProvider.GetPublisherConnectionAsync();

        harness.Connection.Raise(x => x.ConnectionBlockedAsync += null, harness.Connection.Object, new ConnectionBlockedEventArgs("low memory"));

        var blocked = await CreateHealthCheck(harness).CheckHealthAsync(new HealthCheckContext());

        Assert.Equal("low memory", harness.ConnectionProvider.PublisherBlockedReason);
        Assert.Equal(HealthStatus.Degraded, blocked.Status);
        Assert.Equal("low memory", blocked.Data["publisherBlockedReason"]);
        Assert.Equal(true, blocked.Data["publisherConnectionOpen"]);

        harness.Connection.Raise(x => x.ConnectionUnblockedAsync += null, harness.Connection.Object, new AsyncEventArgs());

        var unblocked = await CreateHealthCheck(harness).CheckHealthAsync(new HealthCheckContext());

        Assert.Null(harness.ConnectionProvider.PublisherBlockedReason);
        Assert.Equal(HealthStatus.Healthy, unblocked.Status);
        Assert.False(unblocked.Data.ContainsKey("publisherBlockedReason"));
    }

    [Fact]
    public async Task CheckHealthAsync_ShouldUseFallbackReasonWhenBrokerSendsNone()
    {
        var harness = new RabbitMQTestHarness();

        await harness.ConnectionProvider.GetPublisherConnectionAsync();

        harness.Connection.Raise(x => x.ConnectionBlockedAsync += null, harness.Connection.Object, new ConnectionBlockedEventArgs(" "));

        var result = await CreateHealthCheck(harness).CheckHealthAsync(new HealthCheckContext());

        Assert.Equal(HealthStatus.Degraded, result.Status);
        Assert.Equal("blocked", result.Data["publisherBlockedReason"]);
    }

    [Fact]
    public async Task CheckHealthAsync_ShouldPreferUnhealthyConsumersOverBlockedPublisher()
    {
        var harness = new RabbitMQTestHarness(new RabbitMqOptions { Enable = true, Hostname = "localhost", ConsumerUnhealthyAfterSeconds = 60 });

        await harness.Client.StartConsumingAsync(typeof(SupervisorTestEvent), typeof(IEventHandler<SupervisorTestEvent>), CancellationToken.None);
        await harness.ConnectionProvider.GetPublisherConnectionAsync();

        harness.Connection.Raise(x => x.ConnectionBlockedAsync += null, harness.Connection.Object, new ConnectionBlockedEventArgs("disk"));
        harness.Channels[0].IsOpen = false;

        var restoring = await CreateHealthCheck(harness).CheckHealthAsync(new HealthCheckContext());

        Assert.Equal(HealthStatus.Degraded, restoring.Status);
        Assert.Equal("disk", restoring.Data["publisherBlockedReason"]);
        Assert.Equal(1, restoring.Data["inactiveConsumers"]);
    }

    [Fact]
    public async Task CheckHealthAsync_ShouldBeHealthyWithoutPublisherConnection()
    {
        var harness = new RabbitMQTestHarness();

        await harness.Client.StartConsumingAsync(typeof(SupervisorTestEvent), typeof(IEventHandler<SupervisorTestEvent>), CancellationToken.None);

        var result = await CreateHealthCheck(harness).CheckHealthAsync(new HealthCheckContext());

        Assert.Equal(HealthStatus.Healthy, result.Status);
        Assert.Equal(false, result.Data["publisherConnectionOpen"]);
        Assert.Equal(true, result.Data["consumerConnectionOpen"]);
    }

    private static RabbitMQHealthCheck CreateHealthCheck(RabbitMQTestHarness harness)
    {
        return new RabbitMQHealthCheck(harness.ConnectionProvider, harness.OptionsMonitor, harness.Clock.Object, harness.Client);
    }
}
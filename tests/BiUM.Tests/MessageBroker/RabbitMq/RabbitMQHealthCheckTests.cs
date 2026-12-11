using BiUM.Core.Common.Configs;
using BiUM.Core.MessageBroker;
using BiUM.Infrastructure.Services.MessageBroker.RabbitMQ;
using FluentAssertions;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Moq;
using Xunit;

namespace BiUM.Tests.MessageBroker.RabbitMq;

public sealed class RabbitMQHealthCheckTests
{
    private static RabbitMQHealthCheck CreateHealthCheck(RabbitMQTestHarness harness, bool withClient = true)
    {
        return new RabbitMQHealthCheck(harness.ConnectionProvider, harness.OptionsMonitor, harness.Clock.Object, withClient ? harness.Client : null);
    }

    [Fact]
    public async Task Healthy_when_rabbitmq_is_disabled()
    {
        var harness = new RabbitMQTestHarness(new RabbitMqOptions { Enable = false });

        var result = await CreateHealthCheck(harness).CheckHealthAsync(new HealthCheckContext());

        result.Status.Should().Be(HealthStatus.Healthy);
    }

    [Fact]
    public async Task Unhealthy_when_client_is_missing()
    {
        var harness = new RabbitMQTestHarness();

        var result = await CreateHealthCheck(harness, withClient: false).CheckHealthAsync(new HealthCheckContext());

        result.Status.Should().Be(HealthStatus.Unhealthy);
    }

    [Fact]
    public async Task Healthy_when_all_consumers_are_active_and_does_not_open_connections()
    {
        var harness = new RabbitMQTestHarness();

        await harness.Client.StartConsumingAsync(typeof(SupervisorTestEvent), typeof(IEventHandler<SupervisorTestEvent>), CancellationToken.None);

        var result = await CreateHealthCheck(harness).CheckHealthAsync(new HealthCheckContext());

        result.Status.Should().Be(HealthStatus.Healthy);
        result.Data["consumers"].Should().Be(1);
        harness.Factory.Verify(x => x.CreateConnectionAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task Degraded_while_a_consumer_is_being_restored()
    {
        var harness = new RabbitMQTestHarness();

        await harness.Client.StartConsumingAsync(typeof(SupervisorTestEvent), typeof(IEventHandler<SupervisorTestEvent>), CancellationToken.None);

        harness.Channels[0].IsOpen = false;

        var result = await CreateHealthCheck(harness).CheckHealthAsync(new HealthCheckContext());

        result.Status.Should().Be(HealthStatus.Degraded);
        result.Data["inactiveConsumers"].Should().Be(1);
    }

    [Fact]
    public async Task Unhealthy_when_a_consumer_stays_inactive_longer_than_threshold()
    {
        var harness = new RabbitMQTestHarness(new RabbitMqOptions { Enable = true, Hostname = "localhost", ConsumerUnhealthyAfterSeconds = 60 })
        {
            FailNextChannelCreations = 100
        };

        var act = () => harness.Client.StartConsumingAsync(typeof(SupervisorTestEvent), typeof(IEventHandler<SupervisorTestEvent>), CancellationToken.None);

        await act.Should().ThrowAsync<InvalidOperationException>();

        harness.Now = harness.Now.AddSeconds(61);

        var result = await CreateHealthCheck(harness).CheckHealthAsync(new HealthCheckContext());

        result.Status.Should().Be(HealthStatus.Unhealthy);
    }

    [Fact]
    public void Connection_factory_leaves_recovery_to_the_consumer_supervisor()
    {
        var factory = Microsoft.Extensions.DependencyInjection.RabbitMqServiceCollectionExtensions.CreateConnectionFactory(
            new RabbitMqOptions { Enable = true, Hostname = "localhost", UserName = "u", Password = "p" });

        factory.AutomaticRecoveryEnabled.Should().BeFalse();
        factory.TopologyRecoveryEnabled.Should().BeFalse();
    }
}
using BiUM.Core.Common.Configs;
using BiUM.Core.MessageBroker;
using FluentAssertions;
using Moq;
using Xunit;

namespace BiUM.Tests.MessageBroker.RabbitMq;

public sealed class RabbitMQConsumerSupervisorTests
{
    [Fact]
    public async Task StartConsumingAsync_always_sets_default_prefetch()
    {
        var harness = new RabbitMQTestHarness();

        await harness.Client.StartConsumingAsync(typeof(SupervisorTestEvent), typeof(IEventHandler<SupervisorTestEvent>), CancellationToken.None);

        harness.Channels.Should().ContainSingle();
        harness.Channels[0].PrefetchCount.Should().Be(100);
        harness.Channels[0].ConsumerDispatchConcurrency.Should().Be(1);
    }

    [Fact]
    public async Task StartConsumingAsync_uses_configured_prefetch()
    {
        var harness = new RabbitMQTestHarness(new RabbitMqOptions { Enable = true, Hostname = "localhost", PrefetchCount = 40 });

        await harness.Client.StartConsumingAsync(typeof(SupervisorTestEvent), typeof(IEventHandler<SupervisorTestEvent>), CancellationToken.None);

        harness.Channels[0].PrefetchCount.Should().Be(40);
    }

    [Fact]
    public async Task StartConsumingAsync_prefers_event_prefetch_and_never_goes_below_concurrency()
    {
        var harness = new RabbitMQTestHarness();

        await harness.Client.StartConsumingAsync(typeof(PrefetchTestEvent), typeof(IEventHandler<PrefetchTestEvent>), CancellationToken.None);
        await harness.Client.StartConsumingAsync(typeof(ConcurrentTestEvent), typeof(IEventHandler<ConcurrentTestEvent>), CancellationToken.None);

        harness.Channels[0].PrefetchCount.Should().Be(250);
        harness.Channels[1].PrefetchCount.Should().Be(8);
        harness.Channels[1].ConsumerDispatchConcurrency.Should().Be(8);
    }

    [Fact]
    public async Task StartConsumingAsync_batch_handler_uses_single_dispatch_and_twice_the_batch_size_as_prefetch()
    {
        var harness = new RabbitMQTestHarness();

        await harness.Client.StartConsumingAsync(typeof(BatchTestEvent), typeof(IBatchEventHandler<BatchTestEvent>), CancellationToken.None);

        harness.Channels[0].ConsumerDispatchConcurrency.Should().Be(1);
        harness.Channels[0].PrefetchCount.Should().Be(400);
    }

    [Fact]
    public async Task GetConsumerHealth_reports_active_consumers()
    {
        var harness = new RabbitMQTestHarness();

        await harness.Client.StartConsumingAsync(typeof(SupervisorTestEvent), typeof(IEventHandler<SupervisorTestEvent>), CancellationToken.None);

        var health = harness.Client.GetConsumerHealth();

        health.Total.Should().Be(1);
        health.Inactive.Should().Be(0);
        health.OldestInactiveSince.Should().BeNull();
    }

    [Fact]
    public async Task EnsureConsumersAsync_restarts_consumer_when_channel_is_closed()
    {
        var harness = new RabbitMQTestHarness();

        await harness.Client.StartConsumingAsync(typeof(SupervisorTestEvent), typeof(IEventHandler<SupervisorTestEvent>), CancellationToken.None);

        harness.Channels[0].IsOpen = false;

        harness.Client.GetConsumerHealth().Inactive.Should().Be(1);

        await harness.Client.EnsureConsumersAsync(CancellationToken.None);

        harness.Channels.Should().HaveCount(2);
        harness.Channels[1].IsOpen.Should().BeTrue();
        harness.Channels[1].Queue.Should().Be(harness.Channels[0].Queue);
        harness.Client.GetConsumerHealth().Inactive.Should().Be(0);
    }

    [Fact]
    public async Task EnsureConsumersAsync_reconnects_when_connection_was_lost()
    {
        var harness = new RabbitMQTestHarness();

        await harness.Client.StartConsumingAsync(typeof(SupervisorTestEvent), typeof(IEventHandler<SupervisorTestEvent>), CancellationToken.None);

        harness.ConnectionOpen = false;
        harness.Channels[0].IsOpen = false;

        await harness.Client.EnsureConsumersAsync(CancellationToken.None);

        harness.Factory.Verify(x => x.CreateConnectionAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Exactly(2));
        harness.Channels.Should().HaveCount(2);
    }

    [Fact]
    public async Task Failed_start_is_retried_by_supervisor_after_backoff()
    {
        var harness = new RabbitMQTestHarness { FailNextChannelCreations = 1 };

        var act = () => harness.Client.StartConsumingAsync(typeof(SupervisorTestEvent), typeof(IEventHandler<SupervisorTestEvent>), CancellationToken.None);

        await act.Should().ThrowAsync<InvalidOperationException>();

        var health = harness.Client.GetConsumerHealth();

        health.Total.Should().Be(1);
        health.Inactive.Should().Be(1);
        health.OldestInactiveSince.Should().Be(harness.Now);

        await harness.Client.EnsureConsumersAsync(CancellationToken.None);

        harness.Channels.Should().BeEmpty();

        harness.Now = harness.Now.AddSeconds(1);

        await harness.Client.EnsureConsumersAsync(CancellationToken.None);

        harness.Channels.Should().ContainSingle();
        harness.Client.GetConsumerHealth().Inactive.Should().Be(0);
    }

    [Fact]
    public async Task Retry_backoff_grows_and_is_capped()
    {
        var harness = new RabbitMQTestHarness(new RabbitMqOptions { Enable = true, Hostname = "localhost", ConsumerRecoveryMaxDelaySeconds = 4 })
        {
            FailNextChannelCreations = 10
        };

        var act = () => harness.Client.StartConsumingAsync(typeof(SupervisorTestEvent), typeof(IEventHandler<SupervisorTestEvent>), CancellationToken.None);

        await act.Should().ThrowAsync<InvalidOperationException>();

        harness.Now = harness.Now.AddSeconds(1);
        await harness.Client.EnsureConsumersAsync(CancellationToken.None);

        harness.FailNextChannelCreations.Should().Be(8);

        harness.Now = harness.Now.AddSeconds(1);
        await harness.Client.EnsureConsumersAsync(CancellationToken.None);

        harness.FailNextChannelCreations.Should().Be(8);

        harness.Now = harness.Now.AddSeconds(1);
        await harness.Client.EnsureConsumersAsync(CancellationToken.None);

        harness.FailNextChannelCreations.Should().Be(7);

        harness.Now = harness.Now.AddSeconds(4);
        await harness.Client.EnsureConsumersAsync(CancellationToken.None);

        harness.FailNextChannelCreations.Should().Be(6);

        harness.Now = harness.Now.AddSeconds(4);
        await harness.Client.EnsureConsumersAsync(CancellationToken.None);

        harness.FailNextChannelCreations.Should().Be(5);
    }

    [Fact]
    public async Task StartConsumingAsync_is_idempotent_for_same_handler()
    {
        var harness = new RabbitMQTestHarness();

        await harness.Client.StartConsumingAsync(typeof(SupervisorTestEvent), typeof(IEventHandler<SupervisorTestEvent>), CancellationToken.None);
        await harness.Client.StartConsumingAsync(typeof(SupervisorTestEvent), typeof(IEventHandler<SupervisorTestEvent>), CancellationToken.None);

        harness.Channels.Should().ContainSingle();
        harness.Client.GetConsumerHealth().Total.Should().Be(1);
    }

    [Fact]
    public async Task DisposeAsync_closes_channels_and_stops_supervision()
    {
        var harness = new RabbitMQTestHarness();

        await harness.Client.StartConsumingAsync(typeof(SupervisorTestEvent), typeof(IEventHandler<SupervisorTestEvent>), CancellationToken.None);

        await harness.Client.DisposeAsync();

        harness.Channels[0].IsOpen.Should().BeFalse();

        await harness.Client.EnsureConsumersAsync(CancellationToken.None);

        harness.Channels.Should().ContainSingle();
    }

    [Fact]
    public async Task Disabled_client_does_not_register_consumers()
    {
        var harness = new RabbitMQTestHarness(new RabbitMqOptions { Enable = false });

        await harness.Client.StartConsumingAsync(typeof(SupervisorTestEvent), typeof(IEventHandler<SupervisorTestEvent>), CancellationToken.None);

        harness.Channels.Should().BeEmpty();
        harness.Client.GetConsumerHealth().Total.Should().Be(0);
    }
}

[Event(Exchange = "tests")]
public sealed class SupervisorTestEvent : BaseEvent
{
}

[Event(Exchange = "tests", PrefetchCount = 250)]
public sealed class PrefetchTestEvent : BaseEvent
{
}

[Event(Exchange = "tests", ConsumerConcurrency = 8, PrefetchCount = 4)]
public sealed class ConcurrentTestEvent : BaseEvent
{
}

[Event(Exchange = "tests", BatchSize = 200)]
public sealed class BatchTestEvent : BaseEvent
{
}
using BiUM.Core.Common.Configs;
using BiUM.Core.MessageBroker;
using BiUM.Core.MessageBroker.EntityEvents;
using BiUM.Core.MessageBroker.Events;
using BiUM.Core.MessageBroker.RabbitMQ;
using BiUM.Infrastructure.Services.MessageBroker.RabbitMQ;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Moq;
using System.Collections.Concurrent;
using Xunit;

namespace BiUM.Tests.MessageBroker.RabbitMq;

public sealed class RabbitMQListenerServiceTests
{
    [Fact]
    public async Task ExecuteAsync_ShouldDoNothingWhenRabbitMqIsDisabled()
    {
        var client = new Mock<IRabbitMQClient>(MockBehavior.Strict);
        var service = CreateService(client.Object, new RabbitMqOptions { Enable = false }, useCompensation: true);

        await service.StartAsync(CancellationToken.None);
        await service.ExecuteTask!.WaitAsync(TimeSpan.FromSeconds(10));
        await service.StopAsync(CancellationToken.None);

        client.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task ExecuteAsync_ShouldStartConsumingForEveryConsumableHandler()
    {
        var calls = new ConcurrentQueue<(Type Event, Type Handler)>();
        var client = CreateRecordingClient(calls);
        var service = CreateService(client.Object, new RabbitMqOptions { Enable = true, Hostname = "localhost" }, useCompensation: true);
        var expected = RabbitMQUtils.GetConsumableHandlers(RabbitMQUtils.GetAllHandlers()).Select(h => (h.Event, h.Interface)).ToList();

        await service.StartAsync(CancellationToken.None);
        await WaitUntilAsync(() => calls.Count >= expected.Count);
        await service.StopAsync(CancellationToken.None);

        Assert.Contains((typeof(BatchTestEvent), typeof(IBatchEventHandler<BatchTestEvent>)), calls);
        Assert.Equal(expected.Count, calls.Count);
        Assert.All(expected, e => Assert.Contains(e, calls));
    }

    [Fact]
    public async Task ExecuteAsync_ShouldSkipCompensationFinalizedEventWhenCompensationIsDisabled()
    {
        var calls = new ConcurrentQueue<(Type Event, Type Handler)>();
        var client = CreateRecordingClient(calls);
        var service = CreateService(client.Object, new RabbitMqOptions { Enable = true, Hostname = "localhost" }, useCompensation: false);

        await service.StartAsync(CancellationToken.None);
        await WaitUntilAsync(() => calls.Any(c => c.Event == typeof(BatchTestEvent)));
        await service.StopAsync(CancellationToken.None);

        Assert.DoesNotContain(calls, c => c.Event == typeof(CompensationSessionFinalizedEvent));
    }

    [Fact]
    public async Task ExecuteAsync_ShouldContinueWhenStartingAConsumerFails()
    {
        var calls = new ConcurrentQueue<(Type Event, Type Handler)>();
        var client = new Mock<IRabbitMQClient>();

        client.Setup(x => x.StartConsumingAsync(It.IsAny<Type>(), It.IsAny<Type>(), It.IsAny<CancellationToken>()))
            .Callback<Type, Type, CancellationToken>((e, h, _) => calls.Enqueue((e, h)))
            .ThrowsAsync(new InvalidOperationException("broker down"));
        client.Setup(x => x.StartConsumingEntityEventsAsync(It.IsAny<EntityEventSubscription>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new InvalidOperationException("broker down"));

        var service = CreateService(client.Object, new RabbitMqOptions { Enable = true, Hostname = "localhost" }, useCompensation: true);
        var expectedCount = RabbitMQUtils.GetConsumableHandlers(RabbitMQUtils.GetAllHandlers()).Count;

        await service.StartAsync(CancellationToken.None);
        await WaitUntilAsync(() => calls.Count >= expectedCount);

        Assert.False(service.ExecuteTask!.IsFaulted);

        await service.StopAsync(CancellationToken.None);

        Assert.Equal(expectedCount, calls.Count);
    }

    [Fact]
    public async Task ExecuteAsync_ShouldSuperviseConsumersAndRestoreClosedChannels()
    {
        var harness = new RabbitMQTestHarness(new RabbitMqOptions { Enable = true, Hostname = "localhost", NetworkRecoveryIntervalSeconds = 1 });
        var service = new RabbitMQListenerService(
            harness.Client,
            harness.OptionsMonitor,
            Options.Create(new BiAppOptions { Environment = "Test", Domain = "Tests", UseCompensation = true }),
            NullLogger<RabbitMQListenerService>.Instance);

        var supervisor = (IRabbitMQConsumerSupervisor)harness.Client;
        var expected = RabbitMQUtils.GetConsumableHandlers(RabbitMQUtils.GetAllHandlers()).Count;

        await service.StartAsync(CancellationToken.None);
        await WaitUntilAsync(() => supervisor.GetConsumerHealth() is { } health && health.Total >= expected && health.Inactive == 0);

        var before = supervisor.GetConsumerHealth();
        var initialChannels = harness.Channels.Count;

        Assert.True(before.Total >= expected);
        Assert.Equal(0, before.Inactive);

        foreach (var channel in harness.Channels.ToList())
        {
            channel.IsOpen = false;
        }

        Assert.Equal(before.Total, supervisor.GetConsumerHealth().Inactive);

        await WaitUntilAsync(() => supervisor.GetConsumerHealth().Inactive == 0, TimeSpan.FromSeconds(15));
        await service.StopAsync(CancellationToken.None);

        Assert.Equal(0, supervisor.GetConsumerHealth().Inactive);
        Assert.True(harness.Channels.Count >= initialChannels + before.Total);
        Assert.True(service.ExecuteTask!.IsCompletedSuccessfully);
    }

    private static Mock<IRabbitMQClient> CreateRecordingClient(ConcurrentQueue<(Type Event, Type Handler)> calls)
    {
        var client = new Mock<IRabbitMQClient>();

        client.Setup(x => x.StartConsumingAsync(It.IsAny<Type>(), It.IsAny<Type>(), It.IsAny<CancellationToken>()))
            .Callback<Type, Type, CancellationToken>((e, h, _) => calls.Enqueue((e, h)))
            .Returns(Task.CompletedTask);
        client.Setup(x => x.StartConsumingEntityEventsAsync(It.IsAny<EntityEventSubscription>(), It.IsAny<CancellationToken>()))
            .Returns(Task.CompletedTask);

        return client;
    }

    private static RabbitMQListenerService CreateService(IRabbitMQClient client, RabbitMqOptions options, bool useCompensation)
    {
        var monitor = new Mock<IOptionsMonitor<RabbitMqOptions>>();

        monitor.Setup(x => x.Get(RabbitMqOptions.DefaultClientKey)).Returns(options);

        return new RabbitMQListenerService(
            client,
            monitor.Object,
            Options.Create(new BiAppOptions { Environment = "Test", Domain = "Tests", UseCompensation = useCompensation }),
            NullLogger<RabbitMQListenerService>.Instance);
    }

    private static async Task WaitUntilAsync(Func<bool> condition, TimeSpan? timeout = null)
    {
        var deadline = DateTime.UtcNow + (timeout ?? TimeSpan.FromSeconds(10));

        while (!condition() && DateTime.UtcNow < deadline)
        {
            await Task.Delay(20);
        }
    }
}
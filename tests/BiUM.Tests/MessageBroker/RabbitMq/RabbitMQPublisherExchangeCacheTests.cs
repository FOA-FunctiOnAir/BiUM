using BiUM.Core.MessageBroker.Events;
using RabbitMQ.Client;
using RabbitMQ.Client.Events;
using Xunit;

namespace BiUM.Tests.MessageBroker.RabbitMq;

public sealed class RabbitMQPublisherExchangeCacheTests
{
    [Fact]
    public async Task PublishAsync_ShouldDeclareExchangeOnlyOnceForRepeatedPublishes()
    {
        var harness = new RabbitMQTestHarness();

        await harness.Client.PublishAsync(CreateEvent(), CancellationToken.None);
        await harness.Client.PublishAsync(CreateEvent(), CancellationToken.None);
        await harness.Client.PublishAsync(CreateEvent(), CancellationToken.None);

        Assert.Equal(1, CountExchangeDeclares(harness));
    }

    [Fact]
    public async Task PublishAsync_ShouldDeclareAgainAfterPublisherConnectionIsRecreated()
    {
        var harness = new RabbitMQTestHarness();

        await harness.Client.PublishAsync(CreateEvent(), CancellationToken.None);

        harness.ConnectionOpen = false;

        await harness.ConnectionProvider.GetPublisherConnectionAsync();

        harness.ConnectionOpen = true;

        await harness.Client.PublishAsync(CreateEvent(), CancellationToken.None);

        Assert.Equal(2, CountExchangeDeclares(harness));
    }

    [Fact]
    public async Task PublishAsync_ShouldDeclareAgainAfterChannelClosedWithNotFound()
    {
        var harness = new RabbitMQTestHarness();

        await harness.Client.PublishAsync(CreateEvent(), CancellationToken.None);

        var state = harness.Channels.Single();

        Assert.NotNull(state.ShutdownHandler);

        await state.ShutdownHandler!(state.Mock.Object, new ShutdownEventArgs(ShutdownInitiator.Peer, Constants.NotFound, "NOT_FOUND - no exchange"));

        await harness.Client.PublishAsync(CreateEvent(), CancellationToken.None);

        Assert.Equal(2, CountExchangeDeclares(harness));
    }

    [Fact]
    public async Task PublishAsync_ShouldKeepCacheWhenChannelClosedForOtherReasons()
    {
        var harness = new RabbitMQTestHarness();

        await harness.Client.PublishAsync(CreateEvent(), CancellationToken.None);

        var state = harness.Channels.Single();

        await state.ShutdownHandler!(state.Mock.Object, new ShutdownEventArgs(ShutdownInitiator.Application, Constants.ReplySuccess, "Goodbye"));

        await harness.Client.PublishAsync(CreateEvent(), CancellationToken.None);

        Assert.Equal(1, CountExchangeDeclares(harness));
    }

    private static SendInformationEvent CreateEvent()
    {
        return new SendInformationEvent { Code = "Test", CustomerId = Guid.NewGuid() };
    }

    private static int CountExchangeDeclares(RabbitMQTestHarness harness)
    {
        return harness.Channels.Sum(c => c.Mock.Invocations.Count(i => i.Method.Name == nameof(IChannel.ExchangeDeclareAsync)));
    }
}
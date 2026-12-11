using BiUM.Core.Common.Configs;
using BiUM.Infrastructure.Services.MessageBroker.RabbitMQ;
using Moq;
using Xunit;

namespace BiUM.Tests.MessageBroker.RabbitMq;

public sealed class RabbitMQPublisherChannelPoolTests
{
    [Fact]
    public async Task GetChannelAsync_ShouldReleaseSlotWhenConnectionProviderThrows()
    {
        var harness = CreateHarness(capacity: 2);

        harness.Factory
            .Setup(x => x.CreateConnectionAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new InvalidOperationException("broker unreachable"));

        var pool = CreatePool(harness);

        for (var i = 0; i < 3; i++)
        {
            var exception = await Assert.ThrowsAsync<InvalidOperationException>(async () => await pool.GetChannelAsync());

            Assert.Equal("broker unreachable", exception.Message);
        }

        harness.Factory.Verify(x => x.CreateConnectionAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Exactly(3));
    }

    [Fact]
    public async Task GetChannelAsync_ShouldReleaseSlotWhenChannelCreationThrows()
    {
        var harness = CreateHarness(capacity: 1);

        harness.FailNextChannelCreations = 2;

        var pool = CreatePool(harness);

        Assert.Equal("broker unavailable", (await Assert.ThrowsAsync<InvalidOperationException>(async () => await pool.GetChannelAsync())).Message);
        Assert.Equal("broker unavailable", (await Assert.ThrowsAsync<InvalidOperationException>(async () => await pool.GetChannelAsync())).Message);

        using var channel = await pool.GetChannelAsync();

        Assert.NotNull(channel.Channel);
    }

    [Fact]
    public async Task GetChannelAsync_ShouldThrowWhenCapacityIsExceededAndRecoverAfterReturn()
    {
        var harness = CreateHarness(capacity: 2);
        var pool = CreatePool(harness);

        var first = await pool.GetChannelAsync();
        var second = await pool.GetChannelAsync();

        var exception = await Assert.ThrowsAsync<InvalidOperationException>(async () => await pool.GetChannelAsync());

        Assert.Equal("RabbitMQ channel pool capacity exceeded", exception.Message);

        first.Dispose();

        using var third = await pool.GetChannelAsync();

        Assert.Same(first.Channel, third.Channel);
        Assert.Equal(2, harness.Channels.Count);

        second.Dispose();
    }

    [Fact]
    public async Task GetChannelAsync_ShouldReplaceClosedPooledChannel()
    {
        var harness = CreateHarness(capacity: 2);
        var pool = CreatePool(harness);

        var first = await pool.GetChannelAsync();

        first.Dispose();
        harness.Channels[0].IsOpen = false;

        using var next = await pool.GetChannelAsync();

        Assert.NotSame(first.Channel, next.Channel);
        Assert.Equal(2, harness.Channels.Count);
        harness.Channels[0].Mock.Verify(x => x.CloseAsync(It.IsAny<ushort>(), It.IsAny<string>(), It.IsAny<bool>(), It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task ReturnChannel_ShouldDropClosedChannelsInsteadOfPoolingThem()
    {
        var harness = CreateHarness(capacity: 1);
        var pool = CreatePool(harness);

        var first = await pool.GetChannelAsync();

        harness.Channels[0].IsOpen = false;
        first.Dispose();

        using var next = await pool.GetChannelAsync();

        Assert.NotSame(first.Channel, next.Channel);
        harness.Channels[0].Mock.Verify(x => x.Dispose(), Times.Once);
    }

    [Fact]
    public async Task Pool_ShouldUseDefaultCapacityWhenConfiguredCapacityIsNotPositive()
    {
        var harness = CreateHarness(capacity: 0);
        var pool = CreatePool(harness);
        var held = new List<RabbitMQPublisherChannelPool.RabbitMQPoolChannel>();

        for (var i = 0; i < 100; i++)
        {
            held.Add(await pool.GetChannelAsync());
        }

        await Assert.ThrowsAsync<InvalidOperationException>(async () => await pool.GetChannelAsync());

        foreach (var channel in held)
        {
            channel.Dispose();
        }
    }

    [Fact]
    public async Task DisposeAsync_ShouldCloseAllPooledChannels()
    {
        var harness = CreateHarness(capacity: 2);
        var pool = CreatePool(harness);

        var first = await pool.GetChannelAsync();
        var second = await pool.GetChannelAsync();

        first.Dispose();
        second.Dispose();

        await pool.DisposeAsync();

        Assert.All(harness.Channels, c => Assert.False(c.IsOpen));
    }

    private static RabbitMQTestHarness CreateHarness(int capacity)
    {
        return new RabbitMQTestHarness(new RabbitMqOptions { Enable = true, Hostname = "localhost", ChannelPoolCapacity = capacity });
    }

    private static RabbitMQPublisherChannelPool CreatePool(RabbitMQTestHarness harness)
    {
        return new RabbitMQPublisherChannelPool(harness.ConnectionProvider, harness.OptionsMonitor, RabbitMqOptions.DefaultClientKey);
    }
}
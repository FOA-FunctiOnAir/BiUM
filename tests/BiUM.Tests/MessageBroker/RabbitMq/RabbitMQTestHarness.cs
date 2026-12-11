using BiUM.Core.Authorization;
using BiUM.Core.Common.Configs;
using BiUM.Core.Serialization;
using BiUM.Infrastructure.Common.Services;
using BiUM.Infrastructure.Services.MessageBroker.RabbitMQ;
using MemoryPack;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Moq;
using RabbitMQ.Client;
using RabbitMQ.Client.Events;

namespace BiUM.Tests.MessageBroker.RabbitMq;

internal sealed class RabbitMQTestHarness
{
    private readonly List<ChannelState> _channels = [];

    public RabbitMQTestHarness(RabbitMqOptions? options = null)
    {
        Options = options ?? new RabbitMqOptions { Enable = true, Hostname = "localhost" };

        Factory
            .Setup(x => x.CreateConnectionAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(() => Connection.Object);

        Connection.SetupGet(x => x.IsOpen).Returns(() => ConnectionOpen);

        Connection
            .Setup(x => x.CreateChannelAsync(It.IsAny<CreateChannelOptions?>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((CreateChannelOptions? channelOptions, CancellationToken _) => CreateChannel(channelOptions));

        Clock.SetupGet(x => x.OffsetNow).Returns(() => Now);

        var optionsMonitor = new Mock<IOptionsMonitor<RabbitMqOptions>>();

        optionsMonitor.Setup(x => x.Get(It.IsAny<string>())).Returns(() => Options);

        OptionsMonitor = optionsMonitor.Object;

        var appOptions = Microsoft.Extensions.Options.Options.Create(new BiAppOptions { Environment = "Test", Domain = "Tests" });

        ConnectionProvider = new RabbitMQConnectionProvider(Factory.Object, appOptions, NullLogger<RabbitMQConnectionProvider>.Instance);

        var services = new ServiceCollection().BuildServiceProvider();

        Client = new RabbitMQClient(
            ConnectionProvider,
            new RabbitMQPublisherChannelPool(ConnectionProvider, OptionsMonitor, RabbitMqOptions.DefaultClientKey),
            new RabbitMQSerializer(MemoryPackSerializerOptions.Default),
            Mock.Of<ICorrelationContextAccessor>(),
            Mock.Of<IHttpContextAccessor>(),
            Mock.Of<ICorrelationContextSerializer>(),
            services.GetRequiredService<IServiceScopeFactory>(),
            Clock.Object,
            appOptions,
            OptionsMonitor,
            RabbitMqOptions.DefaultClientKey,
            NullLogger<RabbitMQClient>.Instance);
    }

    public RabbitMqOptions Options { get; }

    public IOptionsMonitor<RabbitMqOptions> OptionsMonitor { get; }

    public Mock<IConnectionFactory> Factory { get; } = new();

    public Mock<IConnection> Connection { get; } = new();

    public Mock<IDateTimeService> Clock { get; } = new();

    public RabbitMQConnectionProvider ConnectionProvider { get; }

    public RabbitMQClient Client { get; }

    public DateTimeOffset Now { get; set; } = new(2026, 12, 11, 10, 0, 0, TimeSpan.Zero);

    public bool ConnectionOpen { get; set; } = true;

    public int FailNextChannelCreations { get; set; }

    public IReadOnlyList<ChannelState> Channels => _channels;

    private IChannel CreateChannel(CreateChannelOptions? channelOptions)
    {
        if (FailNextChannelCreations > 0)
        {
            FailNextChannelCreations--;

            throw new InvalidOperationException("broker unavailable");
        }

        var state = new ChannelState(channelOptions?.ConsumerDispatchConcurrency);
        var channel = new Mock<IChannel>();

        channel.SetupGet(x => x.IsOpen).Returns(() => state.IsOpen);

        channel
            .Setup(x => x.BasicQosAsync(It.IsAny<uint>(), It.IsAny<ushort>(), It.IsAny<bool>(), It.IsAny<CancellationToken>()))
            .Callback((uint _, ushort prefetchCount, bool _, CancellationToken _) => state.PrefetchCount = prefetchCount)
            .Returns(Task.CompletedTask);

        channel
            .Setup(x => x.BasicConsumeAsync(
                It.IsAny<string>(),
                It.IsAny<bool>(),
                It.IsAny<string>(),
                It.IsAny<bool>(),
                It.IsAny<bool>(),
                It.IsAny<IDictionary<string, object?>?>(),
                It.IsAny<IAsyncBasicConsumer>(),
                It.IsAny<CancellationToken>()))
            .Returns(async (string queue, bool _, string _, bool _, bool _, IDictionary<string, object?>? _, IAsyncBasicConsumer consumer, CancellationToken cancellationToken) =>
            {
                state.Queue = queue;

                await consumer.HandleBasicConsumeOkAsync("consumer-tag", cancellationToken);

                return "consumer-tag";
            });

        channel
            .Setup(x => x.CloseAsync(It.IsAny<ushort>(), It.IsAny<string>(), It.IsAny<bool>(), It.IsAny<CancellationToken>()))
            .Callback(() => state.IsOpen = false)
            .Returns(Task.CompletedTask);

        channel
            .SetupAdd(x => x.ChannelShutdownAsync += It.IsAny<AsyncEventHandler<ShutdownEventArgs>>())
            .Callback((AsyncEventHandler<ShutdownEventArgs> handler) => state.ShutdownHandler += handler);

        state.Mock = channel;

        _channels.Add(state);

        return channel.Object;
    }

    internal sealed class ChannelState
    {
        public ChannelState(ushort? consumerDispatchConcurrency)
        {
            ConsumerDispatchConcurrency = consumerDispatchConcurrency;
        }

        public ushort? ConsumerDispatchConcurrency { get; }

        public bool IsOpen { get; set; } = true;

        public ushort? PrefetchCount { get; set; }

        public string? Queue { get; set; }

        public Mock<IChannel> Mock { get; set; } = null!;

        public AsyncEventHandler<ShutdownEventArgs>? ShutdownHandler { get; set; }
    }
}
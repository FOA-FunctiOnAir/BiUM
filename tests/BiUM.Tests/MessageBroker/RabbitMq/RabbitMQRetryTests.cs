using BiUM.Core.Common.Configs;
using BiUM.Core.MessageBroker;
using BiUM.Infrastructure.Services.MessageBroker.RabbitMQ;
using FluentAssertions;
using Moq;
using RabbitMQ.Client;
using Xunit;

namespace BiUM.Tests.MessageBroker.RabbitMq;

public sealed class RabbitMQRetryTests
{
    private static RabbitMqOptions Options(int maxRetryCount = 3, int[]? delays = null, bool deadLetter = true)
    {
        return new RabbitMqOptions
        {
            Enable = true,
            Hostname = "localhost",
            MaxRetryCount = maxRetryCount,
            RetryDelaysSeconds = delays,
            DeadLetterQueueEnabled = deadLetter
        };
    }

    private static IReadOnlyBasicProperties PropertiesWithRetry(int? retryCount)
    {
        var properties = new BasicProperties();

        if (retryCount is not null)
        {
            properties.Headers = new Dictionary<string, object?> { ["x-retry-count"] = retryCount.Value };
        }

        return properties;
    }

    private static List<(string Exchange, string RoutingKey, BasicProperties Properties)> Publishes(Mock<IChannel> channel)
    {
        return [.. channel.Invocations
            .Where(i => i.Method.Name == nameof(IChannel.BasicPublishAsync))
            .Select(i => ((string)i.Arguments[0], (string)i.Arguments[1], (BasicProperties)i.Arguments[3]))];
    }

    [Fact]
    public void Default_delays_are_5_30_120_seconds()
    {
        var options = Options();

        RabbitMQRetryPolicy.GetRetryDelaysSeconds(options).Should().Equal(5, 30, 120);
        RabbitMQRetryPolicy.GetDelaySeconds(options, 1).Should().Be(5);
        RabbitMQRetryPolicy.GetDelaySeconds(options, 2).Should().Be(30);
        RabbitMQRetryPolicy.GetDelaySeconds(options, 3).Should().Be(120);
        RabbitMQRetryPolicy.GetUsedDelaysSeconds(options).Should().Equal(5, 30, 120);
    }

    [Fact]
    public void Retries_beyond_configured_delays_reuse_the_last_delay()
    {
        var options = Options(maxRetryCount: 5, delays: [10, 60]);

        RabbitMQRetryPolicy.GetDelaySeconds(options, 4).Should().Be(60);
        RabbitMQRetryPolicy.GetUsedDelaysSeconds(options).Should().Equal(10, 60);
    }

    [Fact]
    public void Zero_delay_means_immediate_requeue_without_retry_queue()
    {
        var options = Options(maxRetryCount: 2, delays: [0]);

        RabbitMQRetryPolicy.GetDelaySeconds(options, 1).Should().Be(0);
        RabbitMQRetryPolicy.GetUsedDelaysSeconds(options).Should().BeEmpty();
    }

    [Fact]
    public void Retry_names_carry_the_delay()
    {
        RabbitMQRetryPolicy.GetRetryName(30).Should().Be("common.retry.30s");
    }

    [Fact]
    public async Task Failed_message_is_published_to_the_retry_exchange_with_original_queue_as_routing_key()
    {
        var harness = new RabbitMQTestHarness(Options());
        var channel = new Mock<IChannel>();

        await harness.Client.HandleMessageErrorAsync(channel.Object, 7, PropertiesWithRetry(null), new byte[] { 1 }, "tests.order_created", new InvalidOperationException("x"), CancellationToken.None);

        var publish = Publishes(channel).Should().ContainSingle().Subject;

        publish.Exchange.Should().Be("common.retry.5s");
        publish.RoutingKey.Should().Be("tests.order_created");
        publish.Properties.Headers!["x-retry-count"].Should().Be(1);
        channel.Verify(x => x.BasicAckAsync(7, false, It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task Second_retry_uses_the_second_delay()
    {
        var harness = new RabbitMQTestHarness(Options());
        var channel = new Mock<IChannel>();

        await harness.Client.HandleMessageErrorAsync(channel.Object, 7, PropertiesWithRetry(1), new byte[] { 1 }, "tests.order_created", new InvalidOperationException("x"), CancellationToken.None);

        var publish = Publishes(channel).Should().ContainSingle().Subject;

        publish.Exchange.Should().Be("common.retry.30s");
        publish.Properties.Headers!["x-retry-count"].Should().Be(2);
    }

    [Fact]
    public async Task Message_goes_to_dead_letter_exchange_after_last_retry()
    {
        var harness = new RabbitMQTestHarness(Options());
        var channel = new Mock<IChannel>();

        await harness.Client.HandleMessageErrorAsync(channel.Object, 7, PropertiesWithRetry(3), new byte[] { 1 }, "tests.order_created", new InvalidOperationException("x"), CancellationToken.None);

        var publish = Publishes(channel).Should().ContainSingle().Subject;

        publish.Exchange.Should().Be("common.dlx");
        publish.RoutingKey.Should().Be("tests.order_created");
    }

    [Fact]
    public async Task Zero_delay_requeues_through_the_default_exchange()
    {
        var harness = new RabbitMQTestHarness(Options(delays: [0]));
        var channel = new Mock<IChannel>();

        await harness.Client.HandleMessageErrorAsync(channel.Object, 7, PropertiesWithRetry(null), new byte[] { 1 }, "tests.order_created", new InvalidOperationException("x"), CancellationToken.None);

        var publish = Publishes(channel).Should().ContainSingle().Subject;

        publish.Exchange.Should().BeEmpty();
        publish.RoutingKey.Should().Be("tests.order_created");
    }

    [Fact]
    public async Task Consumer_start_declares_retry_queues_with_ttl_and_default_dead_letter_exchange()
    {
        var harness = new RabbitMQTestHarness(Options());

        await harness.Client.StartConsumingAsync(typeof(RetryTestEvent), typeof(IEventHandler<RetryTestEvent>), CancellationToken.None);

        var channel = harness.Channels.Should().ContainSingle().Subject.Mock;

        var retryQueues = channel.Invocations
            .Where(i => i.Method.Name == nameof(IChannel.QueueDeclareAsync) && ((string)i.Arguments[0]).StartsWith("common.retry.", StringComparison.Ordinal))
            .ToList();

        retryQueues.Select(i => (string)i.Arguments[0]).Should().Equal("common.retry.5s", "common.retry.30s", "common.retry.120s");

        var arguments = (IDictionary<string, object?>)retryQueues[1].Arguments[4]!;

        arguments["x-message-ttl"].Should().Be(30000);
        arguments["x-dead-letter-exchange"].Should().Be(string.Empty);

        channel.Invocations
            .Where(i => i.Method.Name == nameof(IChannel.ExchangeDeclareAsync) && ((string)i.Arguments[0]).StartsWith("common.retry.", StringComparison.Ordinal))
            .Select(i => (string)i.Arguments[1])
            .Should().AllBe(ExchangeType.Fanout);
    }
}

public sealed class RetryTestEvent : BaseEvent
{
}
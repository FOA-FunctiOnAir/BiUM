using BiUM.Contract.Models;
using BiUM.Core.MessageBroker;
using BiUM.Infrastructure.Services.MessageBroker.RabbitMQ;
using FluentAssertions;
using RabbitMQ.Client;
using Xunit;

namespace BiUM.Tests.MessageBroker.RabbitMq;

public sealed class RabbitMQBatchTests
{
    private static RabbitMQBatchItem Item(ulong tag, object? message = null, CorrelationContext? context = null)
    {
        return new RabbitMQBatchItem(tag, new BasicProperties(), new byte[] { 1 }, message ?? new BatchTestEvent(), context ?? CorrelationContext.Empty);
    }

    [Fact]
    public async Task Buffer_flushes_when_batch_size_is_reached()
    {
        var flushed = new List<IReadOnlyList<RabbitMQBatchItem>>();

        await using var buffer = new RabbitMQBatchBuffer(3, (items, _) =>
        {
            flushed.Add(items);

            return Task.CompletedTask;
        });

        await buffer.AddAsync(Item(1), CancellationToken.None);
        await buffer.AddAsync(Item(2), CancellationToken.None);

        flushed.Should().BeEmpty();
        buffer.Count.Should().Be(2);

        await buffer.AddAsync(Item(3), CancellationToken.None);

        flushed.Should().ContainSingle();
        flushed[0].Select(x => x.DeliveryTag).Should().Equal(1UL, 2UL, 3UL);
        buffer.Count.Should().Be(0);
    }

    [Fact]
    public async Task Buffer_flush_without_items_does_nothing()
    {
        var calls = 0;

        await using var buffer = new RabbitMQBatchBuffer(10, (_, _) =>
        {
            calls++;

            return Task.CompletedTask;
        });

        await buffer.FlushAsync(CancellationToken.None);

        calls.Should().Be(0);
    }

    [Fact]
    public async Task Buffer_timer_flushes_partial_batches()
    {
        var flushed = new TaskCompletionSource<IReadOnlyList<RabbitMQBatchItem>>(TaskCreationOptions.RunContinuationsAsynchronously);

        await using var buffer = new RabbitMQBatchBuffer(100, (items, _) =>
        {
            flushed.TrySetResult(items);

            return Task.CompletedTask;
        });

        buffer.StartTimer(TimeSpan.FromMilliseconds(50), _ => { });

        await buffer.AddAsync(Item(7), CancellationToken.None);

        var items = await flushed.Task.WaitAsync(TimeSpan.FromSeconds(5));

        items.Should().ContainSingle().Which.DeliveryTag.Should().Be(7UL);
    }

    [Fact]
    public async Task Buffer_reports_timer_flush_errors_and_keeps_running()
    {
        var errors = 0;
        var calls = 0;
        var secondFlush = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        await using var buffer = new RabbitMQBatchBuffer(100, (_, _) =>
        {
            calls++;

            if (calls == 1)
            {
                throw new InvalidOperationException("db down");
            }

            secondFlush.TrySetResult();

            return Task.CompletedTask;
        });

        buffer.StartTimer(TimeSpan.FromMilliseconds(30), _ => Interlocked.Increment(ref errors));

        await buffer.AddAsync(Item(1), CancellationToken.None);

        await Task.Delay(150);

        await buffer.AddAsync(Item(2), CancellationToken.None);

        await secondFlush.Task.WaitAsync(TimeSpan.FromSeconds(5));

        errors.Should().BeGreaterThan(0);
    }

    [Fact]
    public async Task Disposed_buffer_ignores_new_items()
    {
        var calls = 0;

        var buffer = new RabbitMQBatchBuffer(1, (_, _) =>
        {
            calls++;

            return Task.CompletedTask;
        });

        await buffer.DisposeAsync();

        await buffer.AddAsync(Item(1), CancellationToken.None);

        calls.Should().Be(0);
    }

    [Fact]
    public async Task Invoker_passes_typed_envelopes_with_their_own_correlation_context()
    {
        var handler = new RecordingBatchHandler();
        var tenantA = Guid.NewGuid();
        var tenantB = Guid.NewGuid();

        var first = new BatchTestEvent();
        var second = new BatchTestEvent();

        await RabbitMQBatchInvoker.Get(typeof(BatchTestEvent)).InvokeAsync(
            handler,
            [
                Item(1, first, new CorrelationContext { CorrelationId = Guid.NewGuid(), TenantId = tenantA }),
                Item(2, second, new CorrelationContext { CorrelationId = Guid.NewGuid(), TenantId = tenantB })
            ],
            CancellationToken.None);

        handler.Received.Should().HaveCount(2);
        handler.Received[0].Event.Should().BeSameAs(first);
        handler.Received[0].CorrelationContext.TenantId.Should().Be(tenantA);
        handler.Received[1].Event.Should().BeSameAs(second);
        handler.Received[1].CorrelationContext.TenantId.Should().Be(tenantB);
    }

    [Fact]
    public void Invoker_is_cached_per_event_type()
    {
        RabbitMQBatchInvoker.Get(typeof(BatchTestEvent)).Should().BeSameAs(RabbitMQBatchInvoker.Get(typeof(BatchTestEvent)));
    }

    [Fact]
    public void Event_attribute_defaults_keep_existing_behaviour()
    {
        var attribute = new EventAttribute();

        attribute.ConsumerConcurrency.Should().Be(1);
        attribute.PrefetchCount.Should().Be(0);
        attribute.BatchSize.Should().Be(500);
        attribute.BatchWindowMs.Should().Be(1000);
    }

    private sealed class RecordingBatchHandler : IBatchEventHandler<BatchTestEvent>
    {
        public List<EventEnvelope<BatchTestEvent>> Received { get; } = [];

        public Task HandleAsync(IReadOnlyList<EventEnvelope<BatchTestEvent>> events, CancellationToken cancellationToken = default)
        {
            Received.AddRange(events);

            return Task.CompletedTask;
        }
    }
}
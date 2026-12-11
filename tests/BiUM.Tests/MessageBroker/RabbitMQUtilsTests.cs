using BiUM.Core.MessageBroker;
using BiUM.Core.MessageBroker.Events;
using BiUM.Infrastructure.Services.MessageBroker.RabbitMQ;
using BiUM.Specialized.Services.Compensation;
using FluentAssertions;
using Xunit;

namespace BiUM.Tests.MessageBroker;

public sealed class RabbitMQUtilsTests
{
    [Fact]
    public void GetAllHandlers_includes_compensation_session_finalized_handler()
    {
        _ = typeof(CompensationSessionFinalizedHandler);

        var handlers = RabbitMQUtils.GetAllHandlers().ToList();

        handlers.Should().Contain(t =>
            t.Event == typeof(CompensationSessionFinalizedEvent)
            && t.Implementation == typeof(CompensationSessionFinalizedHandler));
    }

    [Fact]
    public void GetAllHandlers_includes_batch_handlers()
    {
        var handlers = RabbitMQUtils.GetAllHandlers().ToList();

        handlers.Should().Contain(t =>
            t.Event == typeof(UtilsBatchEvent)
            && t.Interface == typeof(IBatchEventHandler<UtilsBatchEvent>)
            && t.Implementation == typeof(UtilsBatchHandler));
    }

    [Fact]
    public void IsBatchHandlerInterface_detects_batch_handler_interfaces_only()
    {
        RabbitMQUtils.IsBatchHandlerInterface(typeof(IBatchEventHandler<UtilsBatchEvent>)).Should().BeTrue();
        RabbitMQUtils.IsBatchHandlerInterface(typeof(IEventHandler<UtilsBatchEvent>)).Should().BeFalse();
        RabbitMQUtils.IsBatchHandlerInterface(typeof(UtilsBatchHandler)).Should().BeFalse();
    }

    [Fact]
    public void GetConsumableHandlers_prefers_batch_handler_over_single_handlers_for_same_event()
    {
        (Type Implementation, Type Interface, Type Event)[] handlers =
        [
            (typeof(UtilsSingleHandler), typeof(IEventHandler<UtilsBatchEvent>), typeof(UtilsBatchEvent)),
            (typeof(UtilsBatchHandler), typeof(IBatchEventHandler<UtilsBatchEvent>), typeof(UtilsBatchEvent)),
            (typeof(UtilsOtherHandler), typeof(IEventHandler<UtilsOtherEvent>), typeof(UtilsOtherEvent))
        ];

        var consumable = RabbitMQUtils.GetConsumableHandlers(handlers);

        consumable.Should().HaveCount(2);
        consumable.Should().Contain(x => x.Implementation == typeof(UtilsBatchHandler));
        consumable.Should().Contain(x => x.Implementation == typeof(UtilsOtherHandler));
        consumable.Should().NotContain(x => x.Implementation == typeof(UtilsSingleHandler));
    }
}

public sealed class UtilsBatchEvent : BaseEvent
{
}

public sealed class UtilsOtherEvent : BaseEvent
{
}

public sealed class UtilsBatchHandler : IBatchEventHandler<UtilsBatchEvent>
{
    public Task HandleAsync(IReadOnlyList<EventEnvelope<UtilsBatchEvent>> events, CancellationToken cancellationToken = default)
    {
        return Task.CompletedTask;
    }
}

public sealed class UtilsSingleHandler : IEventHandler<UtilsBatchEvent>
{
    public Task HandleAsync(UtilsBatchEvent @event, CancellationToken cancellationToken = default)
    {
        return Task.CompletedTask;
    }
}

public sealed class UtilsOtherHandler : IEventHandler<UtilsOtherEvent>
{
    public Task HandleAsync(UtilsOtherEvent @event, CancellationToken cancellationToken = default)
    {
        return Task.CompletedTask;
    }
}
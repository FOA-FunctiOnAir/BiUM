using BiUM.Contract.Models;

namespace BiUM.Core.MessageBroker;

public sealed record EventEnvelope<TEvent>(TEvent Event, CorrelationContext CorrelationContext) where TEvent : IBaseEvent;
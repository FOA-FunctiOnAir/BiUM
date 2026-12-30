using BiUM.Contract.Models;

namespace BiUM.Core.MessageBroker;

public sealed record AfterCommitEvent(IBaseEvent Message, CorrelationContext? CorrelationContext);
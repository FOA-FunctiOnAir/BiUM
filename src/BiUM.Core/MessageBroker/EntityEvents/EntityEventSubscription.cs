using System;

namespace BiUM.Core.MessageBroker.EntityEvents;

public sealed record EntityEventSubscription(
    string SourceDomain,
    string Entity,
    EntityEventKinds Kind,
    Type ModelType,
    Type HandlerServiceType,
    Type HandlerImplementationType,
    ushort ConsumerConcurrency);
using MemoryPack;
using System;

namespace BiUM.Core.MessageBroker.Events;

[Event(Exchange = "configuration", Broadcast = true)]
[MemoryPackable]
public partial class AuthorizationCacheChangedEvent : BaseEvent
{
    public Guid? AccessPointId { get; set; }
    public Guid? UserId { get; set; }
    public Guid? ApplicationClientId { get; set; }
}
using MemoryPack;
using System;

namespace BiUM.Core.MessageBroker.Events;

[Event(Exchange = "authentication", Broadcast = true)]
[MemoryPackable]
public partial class UserSessionStartedEvent : BaseEvent
{
    public Guid UserId { get; set; }
    public Guid? TenantId { get; set; }
    public Guid ApplicationId { get; set; }
}
using MemoryPack;
using System;

namespace BiUM.Core.MessageBroker.Events;

[Event(Exchange = "subscription", Broadcast = true)]
[MemoryPackable]
public partial class LicenseChangedEvent : BaseEvent
{
    public Guid HolderId { get; set; }
}
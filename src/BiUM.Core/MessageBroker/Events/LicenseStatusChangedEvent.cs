using BiUM.Core.Licensing;
using MemoryPack;
using System;

namespace BiUM.Core.MessageBroker.Events;

[Event(Exchange = "subscription", Broadcast = true)]
[MemoryPackable]
public partial class LicenseStatusChangedEvent : BaseEvent
{
    public Guid HolderId { get; set; }
    public LicenseStatus Status { get; set; }
    public DateTime? StatusValidUntil { get; set; }
    public LicenseStatus? NextStatus { get; set; }
}
using MemoryPack;
using System;

namespace BiUM.Core.MessageBroker.Events;

[Event(Exchange = "subscription")]
[MemoryPackable]
public partial class LicenseLimitExceededEvent : BaseEvent
{
    public Guid HolderId { get; set; }
    public string FeatureCode { get; set; } = string.Empty;
    public Guid? ApplicationId { get; set; }
    public long Limit { get; set; }
    public long Used { get; set; }
    public long Requested { get; set; }
    public string? MessageCode { get; set; }
    public bool Enforced { get; set; }
    public DateTime OccurredAt { get; set; }
}
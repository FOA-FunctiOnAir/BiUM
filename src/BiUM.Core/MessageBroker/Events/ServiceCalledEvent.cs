using MemoryPack;
using System;

namespace BiUM.Core.MessageBroker.Events;

[Event(Exchange = "observability")]
[MemoryPackable]
public partial class ServiceCalledEvent : BaseEvent
{
    public Guid ApplicationId { get; set; }
    public Guid? TenantId { get; set; }
    public Guid? UserId { get; set; }
    public Guid? ApplicationClientId { get; set; }
    public Guid? MicroserviceId { get; set; }
    public Guid? ServiceId { get; set; }
    public string? ServiceName { get; set; }
    public string? Endpoint { get; set; }
    public string? HttpMethod { get; set; }
    public long ExecutionTimeMs { get; set; }
    public bool Success { get; set; }
    public string? QueryString { get; set; }
    public int? StatusCode { get; set; }
}
using BiUM.Core.Licensing;
using MemoryPack;
using System;
using System.Collections.Generic;

namespace BiUM.Core.MessageBroker.Events;

[Event(Exchange = "subscription", Broadcast = true)]
[MemoryPackable]
public partial class InvoiceRequestedEvent : BaseEvent
{
    public Guid OrderId { get; set; }
    public Guid HolderId { get; set; }
    public LicenseHolderType HolderType { get; set; }
    public decimal ExchangeRate { get; set; }
    public decimal SubtotalTry { get; set; }
    public decimal VatTotalTry { get; set; }
    public decimal TotalTry { get; set; }
    public DateTime PaidAt { get; set; }
    public List<InvoiceRequestedLine> Lines { get; set; } = [];
}
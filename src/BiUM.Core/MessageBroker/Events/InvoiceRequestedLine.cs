using MemoryPack;

namespace BiUM.Core.MessageBroker.Events;

[MemoryPackable]
public partial class InvoiceRequestedLine
{
    public string Description { get; set; } = string.Empty;
    public decimal Quantity { get; set; }
    public decimal UnitPriceTry { get; set; }
    public decimal VatRate { get; set; }
    public decimal TotalTry { get; set; }
}
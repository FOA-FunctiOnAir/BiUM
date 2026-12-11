using MemoryPack;

namespace BiUM.Core.MessageBroker.Events;

[Event(Exchange = "subscription", Broadcast = true)]
[MemoryPackable]
public partial class LicenseCatalogChangedEvent : BaseEvent
{
}
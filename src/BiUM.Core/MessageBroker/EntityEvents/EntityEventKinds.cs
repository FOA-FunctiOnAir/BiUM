using System;

namespace BiUM.Core.MessageBroker.EntityEvents;

[Flags]
public enum EntityEventKinds
{
    None = 0,
    Created = 1,
    Updated = 2,
    Deleted = 4,
    All = Created | Updated | Deleted
}
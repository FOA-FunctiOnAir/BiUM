using System;

namespace BiUM.Core.MessageBroker.EntityEvents;

[AttributeUsage(AttributeTargets.Property, Inherited = true, AllowMultiple = false)]
public sealed class EventFieldAttribute : Attribute
{
}
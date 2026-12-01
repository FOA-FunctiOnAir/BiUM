using System;

namespace BiUM.Core.Common.Attributes;

[AttributeUsage(AttributeTargets.Property, AllowMultiple = false, Inherited = true)]
public sealed class BoltLocalAttribute : Attribute
{
}
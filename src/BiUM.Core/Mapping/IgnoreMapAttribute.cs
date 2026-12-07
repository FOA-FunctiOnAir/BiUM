using System;

namespace BiUM.Core.Mapping;

[AttributeUsage(AttributeTargets.Property | AttributeTargets.Field, Inherited = true, AllowMultiple = false)]
public sealed class IgnoreMapAttribute : Attribute
{
}
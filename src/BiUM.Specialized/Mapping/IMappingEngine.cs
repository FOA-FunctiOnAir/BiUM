using BiUM.Core.Mapping;
using System;

namespace BiUM.Specialized.Mapping;

public interface IMappingEngine
{
    string Name { get; }

    IObjectMapper CreateMapper(MappingRegistry registry, IServiceProvider serviceProvider);
}

[AttributeUsage(AttributeTargets.Assembly, AllowMultiple = false)]
public sealed class MappingEngineAttribute : Attribute
{
    public MappingEngineAttribute(Type engineType)
    {
        EngineType = engineType;
    }

    public Type EngineType { get; }
}
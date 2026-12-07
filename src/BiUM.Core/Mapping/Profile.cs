using System;
using System.Collections.Generic;

namespace BiUM.Core.Mapping;

public class Profile
{
    private readonly List<TypeMapDefinition> _typeMaps = [];

    public IReadOnlyList<TypeMapDefinition> TypeMaps => _typeMaps;

    public void CreateMap(Type sourceType, Type destinationType)
    {
        ArgumentNullException.ThrowIfNull(sourceType);
        ArgumentNullException.ThrowIfNull(destinationType);

        _typeMaps.Add(new TypeMapDefinition(sourceType, destinationType));
    }

    public ITypeMapExpression<TSource, TDestination> CreateMap<TSource, TDestination>()
    {
        var definition = new TypeMapDefinition(typeof(TSource), typeof(TDestination), isGeneric: true);

        _typeMaps.Add(definition);

        return new TypeMapExpression<TSource, TDestination>(definition);
    }
}
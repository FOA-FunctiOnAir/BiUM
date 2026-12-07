using BiUM.Core.Mapping;
using BiUM.Mapping.AutoMapper;
using BiUM.Mapping.BiMapper;
using BiUM.Mapping.Mapster;
using BiUM.Specialized.Mapping;
using System.Reflection;
using Xunit;

namespace BiUM.Tests.Helpers;

public static class TestMappers
{
    public const string AutoMapper = "AutoMapper";
    public const string BiMapper = "BiMapper";
    public const string Mapster = "Mapster";

    public static TheoryData<string> Engines => new() { AutoMapper, BiMapper, Mapster };

    public static IObjectMapper Create(string engine, params Assembly[] assemblies)
    {
        var profile = assemblies.Length switch
        {
            0 => new MappingProfile(),
            1 => new MappingProfile(assemblies[0]),
            2 => new MappingProfile(assemblies[0], assemblies[1]),
            _ => new MappingProfile(assemblies[0], assemblies[1], assemblies[2])
        };

        return engine switch
        {
            AutoMapper => AutoMapperMappingEngine.CreateMapper(profile.TypeMaps),
            BiMapper => BiMapperMappingEngine.CreateMapper(profile.TypeMaps),
            Mapster => MapsterMappingEngine.CreateMapper(profile.TypeMaps),
            _ => throw new ArgumentOutOfRangeException(nameof(engine), engine, null)
        };
    }
}
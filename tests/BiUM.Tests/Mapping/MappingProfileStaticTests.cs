using BiUM.Core.Mapping;
using BiUM.Tests.Helpers;
using Xunit;

namespace BiUM.Tests.Mapping;

public class MappingProfileStaticTests
{
    public class Source { public string? Value { get; set; } }

    public class StaticMappingDto : IMapFrom<Source>
    {
        public string? Value { get; set; }

        public static void Mapping(Profile profile)
        {
            profile.CreateMap<Source, StaticMappingDto>();
        }
    }

    public class InstanceMappingDto : IMapFrom<Source>
    {
        public string? Value { get; set; }

        public void Mapping(Profile profile)
        {
            profile.CreateMap<Source, InstanceMappingDto>();
        }
    }

    [Theory]
    [MemberData(nameof(TestMappers.Engines), MemberType = typeof(TestMappers))]
    public void Static_Mapping_method_is_discovered_and_map_is_registered(string engine)
    {
        var mapper = TestMappers.Create(engine, typeof(StaticMappingDto).Assembly);

        var result = mapper.Map<StaticMappingDto>(new Source { Value = "hello" });

        Assert.Equal("hello", result.Value);
    }

    [Theory]
    [MemberData(nameof(TestMappers.Engines), MemberType = typeof(TestMappers))]
    public void Instance_Mapping_method_still_works(string engine)
    {
        var mapper = TestMappers.Create(engine, typeof(InstanceMappingDto).Assembly);

        var result = mapper.Map<InstanceMappingDto>(new Source { Value = "world" });

        Assert.Equal("world", result.Value);
    }

    [Theory]
    [MemberData(nameof(TestMappers.Engines), MemberType = typeof(TestMappers))]
    public void Both_static_and_instance_mappings_can_coexist(string engine)
    {
        var mapper = TestMappers.Create(engine, typeof(StaticMappingDto).Assembly);

        var staticResult = mapper.Map<StaticMappingDto>(new Source { Value = "s" });
        var instanceResult = mapper.Map<InstanceMappingDto>(new Source { Value = "i" });

        Assert.Equal("s", staticResult.Value);
        Assert.Equal("i", instanceResult.Value);
    }
}
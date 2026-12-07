using BiUM.Core.Mapping;
using BiUM.Mapping.AutoMapper;
using BiUM.Mapping.Mapster;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace BiUM.Tests.Mapping;

public class MappingRegistrationTests
{
    public class RegistrationTestProfile : BiUM.Specialized.Mapping.MappingProfile<MappingRegistrationTests>;

    [Fact]
    public void Explicit_AutoMapper_engine_is_used()
    {
        var services = new ServiceCollection();

        services.AddLogging();
        services.AddBiUMMappingEngine<AutoMapperMappingEngine>();
        services.AddBiUMMapping(typeof(MappingRegistrationTests).Assembly);

        using var provider = services.BuildServiceProvider();

        provider.GetRequiredService<IObjectMapper>().Should().BeOfType<AutoMapperObjectMapper>();
    }

    [Fact]
    public void Explicit_Mapster_engine_is_used()
    {
        var services = new ServiceCollection();

        services.AddLogging();
        services.AddBiUMMappingEngine<MapsterMappingEngine>();
        services.AddBiUMMapping(typeof(MappingRegistrationTests).Assembly);

        using var provider = services.BuildServiceProvider();

        provider.GetRequiredService<IObjectMapper>().Should().BeOfType<MapsterObjectMapper>();
    }

    [Fact]
    public void Discovery_fails_when_both_engine_packages_are_referenced()
    {
        var services = new ServiceCollection();

        services.AddLogging();
        services.AddBiUMMapping(typeof(MappingRegistrationTests).Assembly);

        using var provider = services.BuildServiceProvider();

        var act = () => provider.GetRequiredService<IObjectMapper>();

        act.Should().Throw<InvalidOperationException>().WithMessage("*Multiple BiUM mapping engines*");
    }

    [Fact]
    public void Repeated_registration_reuses_one_registry_and_one_mapper()
    {
        var services = new ServiceCollection();

        services.AddLogging();
        services.AddBiUMMappingEngine<AutoMapperMappingEngine>();
        services.AddBiUMMapping(typeof(MappingRegistrationTests).Assembly);
        services.AddBiUMMapping(typeof(MappingRegistrationTests).Assembly);

        services.Count(d => d.ServiceType == typeof(IObjectMapper)).Should().Be(1);
        services.Count(d => d.ServiceType == typeof(BiUM.Specialized.Mapping.MappingRegistry)).Should().Be(1);
    }
}
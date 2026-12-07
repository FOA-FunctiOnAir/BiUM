using AutoMapper;
using AutoMapper.Internal;
using BiUM.Core.Mapping;
using BiUM.Mapping.AutoMapper;
using BiUM.Specialized.Mapping;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using System;
using System.Collections.Generic;

[assembly: MappingEngine(typeof(AutoMapperMappingEngine))]

namespace BiUM.Mapping.AutoMapper;

public sealed class AutoMapperMappingEngine : IMappingEngine
{
    public string Name => "AutoMapper";

    public IObjectMapper CreateMapper(MappingRegistry registry, IServiceProvider serviceProvider)
    {
        var loggerFactory = serviceProvider.GetService<ILoggerFactory>() ?? NullLoggerFactory.Instance;

        var configuration = CreateConfiguration(registry.GetTypeMaps(), loggerFactory);

        return new AutoMapperObjectMapper(configuration, configuration.CreateMapper(serviceProvider.GetService));
    }

    public static IObjectMapper CreateMapper(IReadOnlyList<TypeMapDefinition> typeMaps, ILoggerFactory? loggerFactory = null)
    {
        var configuration = CreateConfiguration(typeMaps, loggerFactory ?? NullLoggerFactory.Instance);

        return new AutoMapperObjectMapper(configuration, configuration.CreateMapper());
    }

    public static MapperConfiguration CreateConfiguration(IReadOnlyList<TypeMapDefinition> typeMaps, ILoggerFactory loggerFactory)
    {
        return new MapperConfiguration(
            cfg =>
            {
                cfg.Internal().MethodMappingEnabled = false;
                cfg.AddProfile(new ReplayProfile(typeMaps));
            },
            loggerFactory);
    }
}
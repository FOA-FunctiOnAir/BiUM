using BiUM.Core.Mapping;
using BiUM.Specialized.Mapping;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;

namespace Microsoft.Extensions.DependencyInjection;

public static class MappingServiceCollectionExtensions
{
    private static readonly string[] KnownEngineAssemblies =
    [
        "BiUM.Mapping.AutoMapper",
        "BiUM.Mapping.BiMapper",
        "BiUM.Mapping.Mapster"
    ];

    public static IServiceCollection AddBiUMMapping(this IServiceCollection services, params Assembly[] assemblies)
    {
        var registry = GetOrAddRegistry(services);

        foreach (var assembly in assemblies)
        {
            registry.AddProfilesFromAssembly(assembly);
        }

        if (services.All(d => d.ServiceType != typeof(IObjectMapper)))
        {
            services.AddSingleton(serviceProvider =>
            {
                var engine = serviceProvider.GetService<IMappingEngine>() ?? DiscoverEngine();

                return engine.CreateMapper(registry, serviceProvider);
            });

            services.AddHostedService<MappingWarmupHostedService>();
        }

        return services;
    }

    public static IServiceCollection AddBiUMMappingEngine<TEngine>(this IServiceCollection services)
        where TEngine : class, IMappingEngine
    {
        services.AddSingleton<IMappingEngine, TEngine>();

        return services;
    }

    private static MappingRegistry GetOrAddRegistry(IServiceCollection services)
    {
        var existing = services.FirstOrDefault(d => d.ServiceType == typeof(MappingRegistry))?.ImplementationInstance as MappingRegistry;

        if (existing is not null)
        {
            return existing;
        }

        var registry = new MappingRegistry();

        services.AddSingleton(registry);

        return registry;
    }

    private static IMappingEngine DiscoverEngine()
    {
        var engines = new List<Type>();

        foreach (var assemblyName in KnownEngineAssemblies)
        {
            Assembly assembly;

            try
            {
                assembly = Assembly.Load(assemblyName);
            }
            catch (FileNotFoundException)
            {
                continue;
            }

            var attribute = assembly.GetCustomAttribute<MappingEngineAttribute>();

            if (attribute is not null)
            {
                engines.Add(attribute.EngineType);
            }
        }

        if (engines.Count == 0)
        {
            throw new InvalidOperationException(
                "No BiUM mapping engine found. Reference BiUM.Mapping.AutoMapper, BiUM.Mapping.BiMapper or BiUM.Mapping.Mapster (BiUMMappingEngine in Directory.Build.props).");
        }

        if (engines.Count > 1)
        {
            throw new InvalidOperationException(
                $"Multiple BiUM mapping engines found ({string.Join(", ", engines.Select(e => e.Name))}). Reference only one engine package or call services.AddBiUMMappingEngine<TEngine>().");
        }

        return (IMappingEngine)Activator.CreateInstance(engines[0])!;
    }
}
using BiUM.Core.Mapping;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;

namespace BiUM.Specialized.Mapping;

public sealed class MappingRegistry
{
    private readonly List<Profile> _profiles = [];
    private readonly HashSet<Type> _profileTypes = [];
    private readonly object _lock = new();

    public IReadOnlyList<Profile> Profiles
    {
        get
        {
            lock (_lock)
            {
                return [.. _profiles];
            }
        }
    }

    public void AddProfile(Profile profile)
    {
        ArgumentNullException.ThrowIfNull(profile);

        lock (_lock)
        {
            if (!_profileTypes.Add(profile.GetType()) && profile.GetType() != typeof(Profile))
            {
                return;
            }

            _profiles.Add(profile);
        }
    }

    public void AddProfilesFromAssembly(Assembly assembly)
    {
        ArgumentNullException.ThrowIfNull(assembly);

        var profileTypes = assembly.GetExportedTypes()
            .Where(t => t is { IsAbstract: false, IsGenericTypeDefinition: false } &&
                        typeof(MappingProfile).IsAssignableFrom(t) &&
                        t.GetConstructor(Type.EmptyTypes) is not null);

        foreach (var profileType in profileTypes)
        {
            AddProfile((Profile)Activator.CreateInstance(profileType)!);
        }
    }

    public IReadOnlyList<TypeMapDefinition> GetTypeMaps()
    {
        return [.. Profiles.SelectMany(p => p.TypeMaps)];
    }
}
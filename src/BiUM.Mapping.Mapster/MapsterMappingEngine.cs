using BiUM.Core.Mapping;
using BiUM.Mapping.Mapster;
using BiUM.Specialized.Mapping;
using Mapster;
using System;
using System.Collections.Generic;
using System.Linq.Expressions;
using System.Reflection;

[assembly: MappingEngine(typeof(MapsterMappingEngine))]

namespace BiUM.Mapping.Mapster;

public sealed class MapsterMappingEngine : IMappingEngine
{
    private static readonly MethodInfo ReplayGenericMethod = typeof(MapsterMappingEngine).GetMethod(nameof(ReplayGeneric), BindingFlags.NonPublic | BindingFlags.Static)!;
    private static readonly MethodInfo ApplyMapFromMethod = typeof(MapsterMappingEngine).GetMethod(nameof(ApplyMapFrom), BindingFlags.NonPublic | BindingFlags.Static)!;

    public string Name => "Mapster";

    public IObjectMapper CreateMapper(MappingRegistry registry, IServiceProvider serviceProvider)
    {
        return CreateMapper(registry.GetTypeMaps());
    }

    public static IObjectMapper CreateMapper(IReadOnlyList<TypeMapDefinition> typeMaps)
    {
        return new MapsterObjectMapper(CreateConfiguration(typeMaps));
    }

    public static TypeAdapterConfig CreateConfiguration(IReadOnlyList<TypeMapDefinition> typeMaps)
    {
        var config = new TypeAdapterConfig();

        config.Default.NameMatchingStrategy(NameMatchingStrategy.IgnoreCase);
        config.Default.Settings.ValueAccessingStrategies.Remove(ValueAccessingStrategy.GetMethod);
        config.Default.AddDestinationTransform(DestinationTransform.EmptyCollectionIfNull);

        foreach (var typeMap in typeMaps)
        {
            ReplayGenericMethod.MakeGenericMethod(typeMap.SourceType, typeMap.DestinationType).Invoke(null, [config, typeMap]);
        }

        return config;
    }

    private static void ReplayGeneric<TSource, TDestination>(TypeAdapterConfig config, TypeMapDefinition typeMap)
    {
        var setter = config.NewConfig<TSource, TDestination>();

        foreach (var memberName in IgnoreMapMembers.Get(typeof(TDestination)))
        {
            setter.Ignore(memberName);
        }

        foreach (var member in typeMap.Members)
        {
            if (member.Kind == MemberMapKind.Ignore)
            {
                setter.Ignore(member.DestinationMemberName);

                continue;
            }

            var sourceExpression = member.SourceExpression
                ?? throw new InvalidOperationException($"Member '{member.DestinationMember}' has no source expression.");

            ApplyMapFromMethod
                .MakeGenericMethod(typeof(TSource), typeof(TDestination), member.DestinationMember.ReturnType, sourceExpression.ReturnType)
                .Invoke(null, [setter, member.DestinationMember, sourceExpression]);
        }

        if (AuditFieldMapping.AppliesTo(typeof(TSource), typeof(TDestination)))
        {
            setter.AfterMapping((source, destination) => AuditFieldMapping.Apply(source, destination));
        }
    }

    private static void ApplyMapFrom<TSource, TDestination, TMember, TSourceMember>(
        TypeAdapterSetter<TSource, TDestination> setter,
        Expression<Func<TDestination, TMember>> destinationMember,
        Expression<Func<TSource, TSourceMember>> sourceMember)
    {
        setter.Map(destinationMember, sourceMember);
    }
}
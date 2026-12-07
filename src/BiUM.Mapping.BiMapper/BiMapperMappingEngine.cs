using BiUM.Core.Mapping;
using BiUM.Mapping.BiMapper;
using BiUM.Specialized.Mapping;
using System;
using System.Collections.Generic;

[assembly: MappingEngine(typeof(BiMapperMappingEngine))]

namespace BiUM.Mapping.BiMapper;

public sealed class BiMapperMappingEngine : IMappingEngine
{
    public string Name => "BiMapper";

    public IObjectMapper CreateMapper(MappingRegistry registry, IServiceProvider serviceProvider)
    {
        return CreateMapper(registry.GetTypeMaps());
    }

    public static IObjectMapper CreateMapper(IReadOnlyList<TypeMapDefinition> typeMaps)
    {
        var profile = new global::BiUM.BiMapper.Profile();

        foreach (var typeMap in typeMaps)
        {
            var expression = profile.CreateMap(typeMap.SourceType, typeMap.DestinationType);

            foreach (var member in typeMap.Members)
            {
                if (member.Kind == MemberMapKind.Ignore)
                {
                    expression.Ignore(member.DestinationMember);

                    continue;
                }

                var sourceExpression = member.SourceExpression
                    ?? throw new InvalidOperationException($"Member '{member.DestinationMember}' has no source expression.");

                if (member.IsPath)
                {
                    expression.ForPath(member.DestinationMember, sourceExpression);
                }
                else
                {
                    expression.ForMember(member.DestinationMember, sourceExpression);
                }
            }
        }

        var configuration = new global::BiUM.BiMapper.MapperConfiguration(options => options
            .AddProfile(profile)
            .ForAllMaps(AuditFieldMapping.CreateAfterMapExpression));

        return new BiMapperObjectMapper(configuration.CreateMapper());
    }
}
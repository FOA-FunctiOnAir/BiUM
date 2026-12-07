using AutoMapper;
using AutoMapper.Internal;
using BiUM.Core.Mapping;
using BiUM.Specialized.Mapping;
using System;
using System.Collections.Generic;
using System.Linq.Expressions;
using System.Reflection;

namespace BiUM.Mapping.AutoMapper;

internal sealed class ReplayProfile : global::AutoMapper.Profile
{
    private static readonly MethodInfo ReplayGenericMethod = typeof(ReplayProfile).GetMethod(nameof(ReplayGeneric), BindingFlags.NonPublic | BindingFlags.Instance)!;
    private static readonly MethodInfo ApplyMapFromMethod = typeof(ReplayProfile).GetMethod(nameof(ApplyMapFrom), BindingFlags.NonPublic | BindingFlags.Static)!;
    private static readonly MethodInfo ApplyIgnoreMethod = typeof(ReplayProfile).GetMethod(nameof(ApplyIgnore), BindingFlags.NonPublic | BindingFlags.Static)!;
    private static readonly MethodInfo ApplyPathMapFromMethod = typeof(ReplayProfile).GetMethod(nameof(ApplyPathMapFrom), BindingFlags.NonPublic | BindingFlags.Static)!;
    private static readonly MethodInfo ApplyPathIgnoreMethod = typeof(ReplayProfile).GetMethod(nameof(ApplyPathIgnore), BindingFlags.NonPublic | BindingFlags.Static)!;

    public ReplayProfile(IReadOnlyList<TypeMapDefinition> typeMaps)
    {
        ApplyAuditFieldMapping();

        foreach (var typeMap in typeMaps)
        {
            if (!typeMap.IsGeneric && typeMap.Members.Count == 0)
            {
                CreateMap(typeMap.SourceType, typeMap.DestinationType);

                continue;
            }

            ReplayGenericMethod.MakeGenericMethod(typeMap.SourceType, typeMap.DestinationType).Invoke(this, [typeMap]);
        }
    }

    private void ApplyAuditFieldMapping()
    {
        ((IProfileExpressionInternal)this).ForAllMaps((typeMap, expression) =>
        {
            foreach (var memberName in IgnoreMapMembers.Get(typeMap.DestinationType))
            {
                expression.ForMember(memberName, o => o.Ignore());
            }

            if (!AuditFieldMapping.AppliesTo(typeMap.SourceType, typeMap.DestinationType))
            {
                return;
            }

            expression.AfterMap(AuditFieldMapping.Apply);
        });
    }

    private void ReplayGeneric<TSource, TDestination>(TypeMapDefinition typeMap)
    {
        var expression = CreateMap<TSource, TDestination>();

        foreach (var member in typeMap.Members)
        {
            var destinationMemberType = member.DestinationMember.ReturnType;

            if (member.Kind == MemberMapKind.Ignore)
            {
                var ignoreMethod = member.IsPath ? ApplyPathIgnoreMethod : ApplyIgnoreMethod;

                ignoreMethod
                    .MakeGenericMethod(typeof(TSource), typeof(TDestination), destinationMemberType)
                    .Invoke(null, [expression, member.DestinationMember]);

                continue;
            }

            var sourceExpression = member.SourceExpression
                ?? throw new InvalidOperationException($"Member '{member.DestinationMember}' has no source expression.");

            var mapFromMethod = member.IsPath ? ApplyPathMapFromMethod : ApplyMapFromMethod;

            mapFromMethod
                .MakeGenericMethod(typeof(TSource), typeof(TDestination), destinationMemberType, sourceExpression.ReturnType)
                .Invoke(null, [expression, member.DestinationMember, sourceExpression]);
        }
    }

    private static void ApplyMapFrom<TSource, TDestination, TMember, TSourceMember>(
        IMappingExpression<TSource, TDestination> expression,
        Expression<Func<TDestination, TMember>> destinationMember,
        Expression<Func<TSource, TSourceMember>> sourceMember)
    {
        expression.ForMember(destinationMember, o => o.MapFrom(sourceMember));
    }

    private static void ApplyIgnore<TSource, TDestination, TMember>(
        IMappingExpression<TSource, TDestination> expression,
        Expression<Func<TDestination, TMember>> destinationMember)
    {
        expression.ForMember(destinationMember, o => o.Ignore());
    }

    private static void ApplyPathMapFrom<TSource, TDestination, TMember, TSourceMember>(
        IMappingExpression<TSource, TDestination> expression,
        Expression<Func<TDestination, TMember>> destinationMember,
        Expression<Func<TSource, TSourceMember>> sourceMember)
    {
        expression.ForPath(destinationMember, o => o.MapFrom(sourceMember));
    }

    private static void ApplyPathIgnore<TSource, TDestination, TMember>(
        IMappingExpression<TSource, TDestination> expression,
        Expression<Func<TDestination, TMember>> destinationMember)
    {
        expression.ForPath(destinationMember, o => o.Ignore());
    }
}
using System;
using System.Linq.Expressions;

namespace BiUM.Core.Mapping;

public interface ITypeMapExpression<TSource, TDestination>
{
    ITypeMapExpression<TSource, TDestination> ForMember<TMember>(
        Expression<Func<TDestination, TMember>> destinationMember,
        Action<IMemberOptions<TSource, TDestination, TMember>> memberOptions);

    ITypeMapExpression<TSource, TDestination> ForPath<TMember>(
        Expression<Func<TDestination, TMember>> destinationMember,
        Action<IMemberOptions<TSource, TDestination, TMember>> memberOptions);
}

public interface IMemberOptions<TSource, TDestination, TMember>
{
    void MapFrom<TSourceMember>(Expression<Func<TSource, TSourceMember>> sourceMember);

    void Ignore();
}

internal sealed class TypeMapExpression<TSource, TDestination> : ITypeMapExpression<TSource, TDestination>
{
    private readonly TypeMapDefinition _definition;

    public TypeMapExpression(TypeMapDefinition definition)
    {
        _definition = definition;
    }

    public ITypeMapExpression<TSource, TDestination> ForMember<TMember>(
        Expression<Func<TDestination, TMember>> destinationMember,
        Action<IMemberOptions<TSource, TDestination, TMember>> memberOptions)
    {
        return AddMember(destinationMember, memberOptions, isPath: false);
    }

    public ITypeMapExpression<TSource, TDestination> ForPath<TMember>(
        Expression<Func<TDestination, TMember>> destinationMember,
        Action<IMemberOptions<TSource, TDestination, TMember>> memberOptions)
    {
        return AddMember(destinationMember, memberOptions, isPath: true);
    }

    private TypeMapExpression<TSource, TDestination> AddMember<TMember>(
        Expression<Func<TDestination, TMember>> destinationMember,
        Action<IMemberOptions<TSource, TDestination, TMember>> memberOptions,
        bool isPath)
    {
        ArgumentNullException.ThrowIfNull(destinationMember);
        ArgumentNullException.ThrowIfNull(memberOptions);

        var options = new MemberOptions<TSource, TDestination, TMember>();

        memberOptions(options);

        if (options.Kind is null)
        {
            throw new InvalidOperationException($"No MapFrom or Ignore configured for member '{destinationMember}' of {typeof(TDestination).Name}.");
        }

        _definition.AddMember(new MemberMapDefinition(destinationMember, options.Kind.Value, isPath, options.SourceExpression));

        return this;
    }
}

internal sealed class MemberOptions<TSource, TDestination, TMember> : IMemberOptions<TSource, TDestination, TMember>
{
    public MemberMapKind? Kind { get; private set; }

    public LambdaExpression? SourceExpression { get; private set; }

    public void MapFrom<TSourceMember>(Expression<Func<TSource, TSourceMember>> sourceMember)
    {
        ArgumentNullException.ThrowIfNull(sourceMember);

        Kind = MemberMapKind.MapFrom;
        SourceExpression = sourceMember;
    }

    public void Ignore()
    {
        Kind = MemberMapKind.Ignore;
        SourceExpression = null;
    }
}
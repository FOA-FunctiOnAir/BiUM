using System;
using System.Collections.Generic;
using System.Linq.Expressions;

namespace BiUM.Core.Mapping;

public sealed class TypeMapDefinition
{
    private readonly List<MemberMapDefinition> _members = [];

    public TypeMapDefinition(Type sourceType, Type destinationType, bool isGeneric = false)
    {
        SourceType = sourceType;
        DestinationType = destinationType;
        IsGeneric = isGeneric;
    }

    public Type SourceType { get; }

    public Type DestinationType { get; }

    public bool IsGeneric { get; }

    public IReadOnlyList<MemberMapDefinition> Members => _members;

    internal void AddMember(MemberMapDefinition member)
    {
        _members.Add(member);
    }
}

public sealed class MemberMapDefinition
{
    public MemberMapDefinition(LambdaExpression destinationMember, MemberMapKind kind, bool isPath, LambdaExpression? sourceExpression)
    {
        DestinationMember = destinationMember;
        Kind = kind;
        IsPath = isPath;
        SourceExpression = sourceExpression;
    }

    public LambdaExpression DestinationMember { get; }

    public MemberMapKind Kind { get; }

    public bool IsPath { get; }

    public LambdaExpression? SourceExpression { get; }

    public string DestinationMemberName => DestinationMember.Body is MemberExpression memberExpression
        ? memberExpression.Member.Name
        : throw new InvalidOperationException($"Destination member expression '{DestinationMember}' must be a member access.");
}

public enum MemberMapKind
{
    MapFrom = 0,
    Ignore = 1
}
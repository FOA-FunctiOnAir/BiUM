using BiUM.Infrastructure.Common.Models;
using BiUM.Specialized.Database;
using System;
using System.Linq.Expressions;
using System.Reflection;

namespace BiUM.Specialized.Mapping;

public static class AuditFieldMapping
{
    private static readonly MethodInfo ToLocalMethod = typeof(AuditFieldMapping).GetMethod(nameof(ToLocal))!;
    private static readonly MethodInfo ToLocalOrNullMethod = typeof(AuditFieldMapping).GetMethod(nameof(ToLocalOrNull))!;

    public static bool AppliesTo(Type sourceType, Type destinationType)
    {
        return destinationType.IsAssignableTo(typeof(BaseDto)) && sourceType.IsAssignableTo(typeof(IBaseEntity));
    }

    public static void Apply(object? source, object? destination)
    {
        if (source is not IBaseEntity entity || destination is not BaseDto dto)
        {
            return;
        }

        dto.CreatedAt = ToLocal(entity.Created, entity.CreatedTime);
        dto.UpdatedAt = ToLocalOrNull(entity.Updated, entity.UpdatedTime);
    }

    public static DateTimeOffset ToLocal(DateOnly date, TimeOnly time)
    {
        return CorrelationContextTimeZone.ConvertToLocal(date, time);
    }

    public static DateTimeOffset? ToLocalOrNull(DateOnly? date, TimeOnly? time)
    {
        return CorrelationContextTimeZone.ConvertToLocalOrNull(date, time);
    }

    public static LambdaExpression? CreateAfterMapExpression(Type sourceType, Type destinationType)
    {
        if (!AppliesTo(sourceType, destinationType))
        {
            return null;
        }

        var source = Expression.Parameter(sourceType, "source");
        var destination = Expression.Parameter(destinationType, "destination");
        var entity = Expression.Convert(source, typeof(IBaseEntity));
        var dto = Expression.Convert(destination, typeof(BaseDto));

        var body = Expression.Block(
            Expression.Assign(
                Expression.Property(dto, nameof(BaseDto.CreatedAt)),
                Expression.Convert(
                    Expression.Call(
                        ToLocalMethod,
                        Expression.Property(entity, nameof(IBaseEntity.Created)),
                        Expression.Property(entity, nameof(IBaseEntity.CreatedTime))),
                    typeof(DateTimeOffset?))),
            Expression.Assign(
                Expression.Property(dto, nameof(BaseDto.UpdatedAt)),
                Expression.Call(
                    ToLocalOrNullMethod,
                    Expression.Property(entity, nameof(IBaseEntity.Updated)),
                    Expression.Property(entity, nameof(IBaseEntity.UpdatedTime)))));

        return Expression.Lambda(body, source, destination);
    }
}
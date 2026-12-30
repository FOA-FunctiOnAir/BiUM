using BiUM.Core.Licensing;
using BiUM.Infrastructure.Common.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.Metadata;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Linq.Expressions;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;

namespace BiUM.Specialized.Services.Licensing;

public abstract class LicenseCapacitySumRegistration
{
    protected LicenseCapacitySumRegistration(string featureCode, CapacityExceededBehavior onExceeded)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(featureCode);

        FeatureCode = featureCode;
        OnExceeded = onExceeded;
    }

    public string FeatureCode { get; }

    public CapacityExceededBehavior OnExceeded { get; }

    public abstract Type EntityType { get; }

    public abstract Task<decimal> SumAsync(DbContext dbContext, Guid holderId, CancellationToken cancellationToken);

    public abstract Task<IReadOnlyList<LicenseCapacitySumChange>> CollectChangesAsync(DbContext dbContext, Guid? fallbackHolderId, CancellationToken cancellationToken);

    public abstract void MarkPending(object entity);
}

public sealed record LicenseCapacitySumChange(
    LicenseCapacitySumRegistration Registration,
    object Entity,
    Guid? CurrentHolderId,
    decimal CurrentValue,
    Guid? OriginalHolderId,
    decimal OriginalValue)
{
    public decimal GetContribution(Guid holderId, bool original)
    {
        return original
            ? OriginalHolderId == holderId ? OriginalValue : 0
            : CurrentHolderId == holderId ? CurrentValue : 0;
    }

    public decimal GetIncrease(Guid holderId)
    {
        return GetContribution(holderId, false) - GetContribution(holderId, true);
    }
}

public sealed class LicenseCapacitySumRegistration<TEntity> : LicenseCapacitySumRegistration
    where TEntity : class
{
    private static readonly MethodInfo QueryPrincipalHolderMethod = typeof(LicenseCapacitySumRegistration<TEntity>)
        .GetMethod(nameof(QueryPrincipalHolderAsync), BindingFlags.NonPublic | BindingFlags.Static)!;

    private readonly Expression<Func<TEntity, bool>> _filter;
    private readonly Expression<Func<TEntity, decimal>> _value;
    private readonly Expression<Func<TEntity, Guid>> _holder;
    private readonly Func<TEntity, bool> _compiledFilter;
    private readonly Func<TEntity, decimal> _compiledValue;
    private readonly IReadOnlyList<MemberInfo> _holderPath;
    private readonly bool _defaultHolder;
    private readonly bool _pendingEntity;

    public LicenseCapacitySumRegistration(
        string featureCode,
        Expression<Func<TEntity, bool>> filter,
        Expression<Func<TEntity, decimal>> value,
        Expression<Func<TEntity, Guid>>? holder,
        CapacityExceededBehavior onExceeded)
        : base(featureCode, onExceeded)
    {
        ArgumentNullException.ThrowIfNull(filter);
        ArgumentNullException.ThrowIfNull(value);

        _pendingEntity = typeof(ILicensePendingEntity).IsAssignableFrom(typeof(TEntity));

        if (onExceeded == CapacityExceededBehavior.MarkPending && !_pendingEntity)
        {
            throw new ArgumentException(
                $"{typeof(TEntity).Name} must implement {nameof(ILicensePendingEntity)} to use {nameof(CapacityExceededBehavior.MarkPending)}.",
                nameof(onExceeded));
        }

        if (holder is null)
        {
            if (!typeof(ITenantBaseEntity).IsAssignableFrom(typeof(TEntity)))
            {
                throw new ArgumentException(
                    $"{typeof(TEntity).Name} is not a tenant entity; pass a holder expression.",
                    nameof(holder));
            }

            var parameter = Expression.Parameter(typeof(TEntity), "e");

            holder = Expression.Lambda<Func<TEntity, Guid>>(Expression.Property(parameter, nameof(ITenantBaseEntity.TenantId)), parameter);

            _defaultHolder = true;
        }

        _holderPath = ParseHolderPath(holder)
            ?? throw new ArgumentException(
                $"The holder of {typeof(TEntity).Name} must be a property path such as e => e.CustomerId or e => e.Site.CustomerId.",
                nameof(holder));

        _filter = filter;
        _value = value;
        _holder = holder;
        _compiledFilter = filter.Compile();
        _compiledValue = value.Compile();
    }

    public override Type EntityType => typeof(TEntity);

    public override async Task<decimal> SumAsync(DbContext dbContext, Guid holderId, CancellationToken cancellationToken)
    {
        return await dbContext.Set<TEntity>()
            .AsNoTracking()
            .Where(BuildSumPredicate(holderId))
            .SumAsync(_value, cancellationToken);
    }

    public override async Task<IReadOnlyList<LicenseCapacitySumChange>> CollectChangesAsync(DbContext dbContext, Guid? fallbackHolderId, CancellationToken cancellationToken)
    {
        var changes = new List<LicenseCapacitySumChange>();
        var navigation = FindHolderNavigation(dbContext);
        var principalCache = new Dictionary<(Type, object), Guid?>();

        foreach (var entry in dbContext.ChangeTracker.Entries<TEntity>())
        {
            if (entry.State is EntityState.Unchanged or EntityState.Detached)
            {
                continue;
            }

            var original = entry.State == EntityState.Added ? null : (TEntity)entry.OriginalValues.ToObject();
            var currentValue = entry.State == EntityState.Deleted ? 0 : GetCountedValue(entry.Entity);
            var originalValue = original is null ? 0 : GetCountedValue(original);

            if (currentValue == 0 && originalValue == 0)
            {
                continue;
            }

            if (entry.State == EntityState.Modified && currentValue == originalValue && !HolderKeyChanged(entry, original!, navigation))
            {
                continue;
            }

            var currentHolder = currentValue == 0
                ? null
                : await ResolveHolderAsync(dbContext, entry, entry.Entity, navigation, false, fallbackHolderId, principalCache, cancellationToken);

            var originalHolder = originalValue == 0
                ? null
                : await ResolveHolderAsync(dbContext, entry, original!, navigation, true, fallbackHolderId, principalCache, cancellationToken);

            if (currentHolder == originalHolder && currentValue == originalValue)
            {
                continue;
            }

            changes.Add(new LicenseCapacitySumChange(this, entry.Entity, currentHolder, currentValue, originalHolder, originalValue));
        }

        return changes;
    }

    public override void MarkPending(object entity)
    {
        if (entity is ILicensePendingEntity pendingEntity)
        {
            pendingEntity.LicensePending = true;
        }
    }

    private static IReadOnlyList<MemberInfo>? ParseHolderPath(Expression<Func<TEntity, Guid>> holder)
    {
        var members = new List<MemberInfo>();
        var node = holder.Body;

        while (true)
        {
            switch (node)
            {
                case UnaryExpression { NodeType: ExpressionType.Convert or ExpressionType.ConvertChecked } unary:
                    node = unary.Operand;

                    break;
                case MemberExpression { Expression: not null } member:
                    if (!(member.Member.Name == nameof(Nullable<Guid>.Value) && Nullable.GetUnderlyingType(member.Expression.Type) is not null))
                    {
                        members.Insert(0, member.Member);
                    }

                    node = member.Expression;

                    break;
                case ParameterExpression parameter when parameter == holder.Parameters[0]:
                    return members.Count == 0 ? null : members;
                default:
                    return null;
            }
        }
    }

    private static object? GetMemberValue(MemberInfo member, object target)
    {
        return member switch
        {
            PropertyInfo property => property.GetValue(target),
            FieldInfo field => field.GetValue(target),
            _ => null
        };
    }

    private static async Task<Guid?> QueryPrincipalHolderAsync<TPrincipal>(
        DbContext dbContext,
        LambdaExpression predicate,
        LambdaExpression selector,
        CancellationToken cancellationToken)
        where TPrincipal : class
    {
        return await dbContext.Set<TPrincipal>()
            .AsNoTracking()
            .Where((Expression<Func<TPrincipal, bool>>)predicate)
            .Select((Expression<Func<TPrincipal, Guid?>>)selector)
            .FirstOrDefaultAsync(cancellationToken);
    }

    private INavigation? FindHolderNavigation(DbContext dbContext)
    {
        if (_holderPath.Count < 2)
        {
            return null;
        }

        var navigation = dbContext.Model.FindEntityType(typeof(TEntity))?.FindNavigation(_holderPath[0].Name);

        return navigation is { IsCollection: false, IsOnDependent: true } ? navigation : null;
    }

    private decimal GetCountedValue(TEntity entity)
    {
        if (entity is IBaseEntity { Deleted: true })
        {
            return 0;
        }

        if (entity is ILicensePendingEntity { LicensePending: true })
        {
            return 0;
        }

        if (!_compiledFilter(entity))
        {
            return 0;
        }

        return Math.Max(0, _compiledValue(entity));
    }

    private bool HolderKeyChanged(EntityEntry<TEntity> entry, TEntity original, INavigation? navigation)
    {
        if (navigation is null)
        {
            return EvaluateInMemory(entry.Entity) != EvaluateInMemory(original);
        }

        return navigation.ForeignKey.Properties.Any(p => !Equals(entry.OriginalValues[p], entry.CurrentValues[p]));
    }

    private Guid? EvaluateInMemory(TEntity entity)
    {
        object? current = entity;

        foreach (var member in _holderPath)
        {
            if (current is null)
            {
                return null;
            }

            current = GetMemberValue(member, current);
        }

        return current as Guid?;
    }

    private async Task<Guid?> ResolveHolderAsync(
        DbContext dbContext,
        EntityEntry<TEntity> entry,
        TEntity entity,
        INavigation? navigation,
        bool original,
        Guid? fallbackHolderId,
        Dictionary<(Type, object), Guid?> principalCache,
        CancellationToken cancellationToken)
    {
        Guid? holderId;

        if (navigation is null)
        {
            holderId = EvaluateInMemory(entity);
        }
        else
        {
            holderId = await ResolveNavigationHolderAsync(dbContext, entry, navigation, original, principalCache, cancellationToken);
        }

        if (holderId == Guid.Empty && _defaultHolder && fallbackHolderId is { } fallback)
        {
            holderId = fallback;
        }

        return holderId;
    }

    private async Task<Guid?> ResolveNavigationHolderAsync(
        DbContext dbContext,
        EntityEntry<TEntity> entry,
        INavigation navigation,
        bool original,
        Dictionary<(Type, object), Guid?> principalCache,
        CancellationToken cancellationToken)
    {
        var foreignKey = navigation.ForeignKey;
        var foreignKeyChanged = foreignKey.Properties.Any(p => !Equals(entry.OriginalValues[p], entry.CurrentValues[p]));

        if (!original || !foreignKeyChanged)
        {
            var inMemory = EvaluateInMemory(entry.Entity);

            if (inMemory is not null)
            {
                return inMemory;
            }
        }

        if (foreignKey.Properties.Count != 1 || foreignKey.PrincipalKey.Properties[0].PropertyInfo is not { } keyProperty)
        {
            return null;
        }

        var keyValue = original ? entry.OriginalValues[foreignKey.Properties[0]] : entry.CurrentValues[foreignKey.Properties[0]];

        if (keyValue is null)
        {
            return null;
        }

        var principalType = foreignKey.PrincipalEntityType.ClrType;
        var cacheKey = (principalType, keyValue);

        if (principalCache.TryGetValue(cacheKey, out var cached))
        {
            return cached;
        }

        var parameter = Expression.Parameter(principalType, "p");

        var predicate = Expression.Lambda(
            Expression.Equal(Expression.Property(parameter, keyProperty), Expression.Constant(keyValue, keyProperty.PropertyType)),
            parameter);

        Expression holderBody = parameter;

        foreach (var member in _holderPath.Skip(1))
        {
            holderBody = Expression.MakeMemberAccess(holderBody, member);
        }

        var selector = Expression.Lambda(Expression.Convert(holderBody, typeof(Guid?)), parameter);

        var task = (Task<Guid?>)QueryPrincipalHolderMethod.MakeGenericMethod(principalType).Invoke(null, [dbContext, predicate, selector, cancellationToken])!;

        var holderId = await task;

        principalCache[cacheKey] = holderId;

        return holderId;
    }

    private Expression<Func<TEntity, bool>> BuildSumPredicate(Guid holderId)
    {
        var parameter = _filter.Parameters[0];
        var holderBody = new ParameterReplacer(_holder.Parameters[0], parameter).Visit(_holder.Body);
        var holderValue = Expression.Property(Expression.Constant(new HolderValue(holderId)), nameof(HolderValue.Value));

        Expression body = Expression.AndAlso(_filter.Body, Expression.Equal(holderBody, holderValue));

        if (_pendingEntity)
        {
            body = Expression.AndAlso(body, Expression.Not(Expression.Property(parameter, nameof(ILicensePendingEntity.LicensePending))));
        }

        return Expression.Lambda<Func<TEntity, bool>>(body, parameter);
    }

    private sealed class HolderValue(Guid value)
    {
        public Guid Value { get; } = value;
    }

    private sealed class ParameterReplacer(ParameterExpression source, ParameterExpression target) : ExpressionVisitor
    {
        protected override Expression VisitParameter(ParameterExpression node)
        {
            return node == source ? target : base.VisitParameter(node);
        }
    }
}
using BiUM.Core.Licensing;
using BiUM.Infrastructure.Common.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Linq.Expressions;
using System.Threading;
using System.Threading.Tasks;

namespace BiUM.Specialized.Services.Licensing;

public abstract class LicenseCapacityRegistration
{
    protected LicenseCapacityRegistration(string featureCode, CapacityExceededBehavior onExceeded)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(featureCode);

        FeatureCode = featureCode;
        OnExceeded = onExceeded;
    }

    public string FeatureCode { get; }

    public CapacityExceededBehavior OnExceeded { get; }

    public abstract Type EntityType { get; }

    public abstract Task<long> CountAsync(DbContext dbContext, Guid holderId, CancellationToken cancellationToken);

    public abstract IReadOnlyList<LicenseCapacityChange> CollectChanges(DbContext dbContext, Guid? fallbackHolderId);

    public abstract void MarkPending(object entity);
}

public sealed record LicenseCapacityChange(LicenseCapacityRegistration Registration, object Entity, Guid? CurrentHolderId, Guid? OriginalHolderId);

public sealed class LicenseCapacityRegistration<TEntity> : LicenseCapacityRegistration
    where TEntity : class
{
    private readonly Expression<Func<TEntity, bool>> _filter;
    private readonly Expression<Func<TEntity, Guid>> _holder;
    private readonly Func<TEntity, bool> _compiledFilter;
    private readonly Func<TEntity, Guid> _compiledHolder;
    private readonly bool _defaultHolder;
    private readonly bool _pendingEntity;

    public LicenseCapacityRegistration(
        string featureCode,
        Expression<Func<TEntity, bool>> filter,
        Expression<Func<TEntity, Guid>>? holder,
        CapacityExceededBehavior onExceeded)
        : base(featureCode, onExceeded)
    {
        ArgumentNullException.ThrowIfNull(filter);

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

        _filter = filter;
        _holder = holder;
        _compiledFilter = filter.Compile();
        _compiledHolder = holder.Compile();
    }

    public override Type EntityType => typeof(TEntity);

    public override async Task<long> CountAsync(DbContext dbContext, Guid holderId, CancellationToken cancellationToken)
    {
        return await dbContext.Set<TEntity>()
            .AsNoTracking()
            .Where(BuildCountPredicate(holderId))
            .LongCountAsync(cancellationToken);
    }

    public override IReadOnlyList<LicenseCapacityChange> CollectChanges(DbContext dbContext, Guid? fallbackHolderId)
    {
        var changes = new List<LicenseCapacityChange>();

        foreach (var entry in dbContext.ChangeTracker.Entries<TEntity>())
        {
            if (entry.State is EntityState.Unchanged or EntityState.Detached)
            {
                continue;
            }

            var current = entry.State == EntityState.Deleted ? null : GetCountedHolder(entry.Entity, fallbackHolderId);
            var original = entry.State == EntityState.Added ? null : GetCountedHolder(GetOriginal(entry), fallbackHolderId);

            if (current == original)
            {
                continue;
            }

            changes.Add(new LicenseCapacityChange(this, entry.Entity, current, original));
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

    private static TEntity GetOriginal(EntityEntry<TEntity> entry)
    {
        return (TEntity)entry.OriginalValues.ToObject();
    }

    private Guid? GetCountedHolder(TEntity entity, Guid? fallbackHolderId)
    {
        if (entity is IBaseEntity { Deleted: true })
        {
            return null;
        }

        if (entity is ILicensePendingEntity { LicensePending: true })
        {
            return null;
        }

        if (!_compiledFilter(entity))
        {
            return null;
        }

        var holderId = _compiledHolder(entity);

        if (holderId == Guid.Empty && _defaultHolder && fallbackHolderId is { } fallback)
        {
            holderId = fallback;
        }

        return holderId;
    }

    private Expression<Func<TEntity, bool>> BuildCountPredicate(Guid holderId)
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
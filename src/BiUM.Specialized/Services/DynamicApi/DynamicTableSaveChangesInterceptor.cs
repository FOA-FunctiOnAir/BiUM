using BiUM.Core.Common.Utils;
using BiUM.Core.Compensation;
using BiUM.Specialized.Services.Crud;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Storage;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace BiUM.Specialized.Services.DynamicApi;

public sealed class DynamicTableSaveChangesInterceptor : SaveChangesInterceptor
{
    private const string IdColumn = "ID";
    private const string DeletedColumn = "DELETED";
    private const string CStatusColumn = "C_STATUS";

    private readonly IDynamicApiExecutionContext _ctx;
    private readonly bool _isReadOnlyRequest;
    private readonly Dictionary<string, CrudTableInfo?> _crudTables = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<PendingSnapshot> _pendingSnapshots = [];

    internal DynamicTableSaveChangesInterceptor(IDynamicApiExecutionContext ctx, IDynamicApiRuntimeInternals runtime)
    {
        _ctx = ctx;
        _isReadOnlyRequest = runtime.IsReadOnlyRequest;
    }

    public override InterceptionResult<int> SavingChanges(DbContextEventData eventData, InterceptionResult<int> result)
    {
        return SavingChangesAsync(eventData, result).AsTask().GetAwaiter().GetResult();
    }

    public override async ValueTask<InterceptionResult<int>> SavingChangesAsync(
        DbContextEventData eventData,
        InterceptionResult<int> result,
        CancellationToken cancellationToken = default)
    {
        var context = eventData.Context;

        if (context is null)
        {
            return result;
        }

        context.ChangeTracker.DetectChanges();

        var entries = context.ChangeTracker.Entries()
            .Where(e => e.State is EntityState.Added or EntityState.Modified or EntityState.Deleted)
            .ToList();

        if (entries.Count == 0)
        {
            return result;
        }

        if (_isReadOnlyRequest)
        {
            throw new InvalidOperationException("dynamic_api_write_not_allowed_on_get");
        }

        await EnlistInMainTransactionAsync(context, cancellationToken);

        var correlation = _ctx.Correlation;
        var session = correlation?.CompensationSessionId is { } s && s != Guid.Empty ? s : (Guid?)null;
        var now = DateTime.UtcNow;

        foreach (var entry in entries)
        {
            var crudTable = await GetCrudTableAsync(entry, cancellationToken);
            var compensatible = crudTable?.Compensatible == true;
            var operation = entry.State switch
            {
                EntityState.Added => CompensationSnapshotOperationType.Insert,
                EntityState.Modified => CompensationSnapshotOperationType.Update,
                _ => CompensationSnapshotOperationType.Delete
            };
            var oldJson = compensatible && session is not null && entry.State != EntityState.Added
                ? Serialize(entry, original: true)
                : null;

            switch (entry.State)
            {
                case EntityState.Added:
                    StampInsert(entry, now);

                    if (compensatible)
                    {
                        SetColumn(entry, CStatusColumn, session is not null ? CompensationStatusCodes.Insert : CompensationStatusCodes.Committed);
                    }

                    break;

                case EntityState.Modified:
                    StampUpdate(entry, now);

                    if (compensatible && session is not null)
                    {
                        SetColumn(entry, CStatusColumn, CompensationStatusCodes.Update);
                    }

                    break;

                case EntityState.Deleted when FindProperty(entry, DeletedColumn) is not null:
                    entry.State = EntityState.Modified;
                    SetDeleted(entry);
                    StampUpdate(entry, now);
                    break;
            }

            if (compensatible && session is not null && crudTable is not null)
            {
                _pendingSnapshots.Add(new PendingSnapshot(entry, crudTable, operation, oldJson));
            }
        }

        return result;
    }

    public override int SavedChanges(SaveChangesCompletedEventData eventData, int result)
    {
        return SavedChangesAsync(eventData, result).AsTask().GetAwaiter().GetResult();
    }

    public override async ValueTask<int> SavedChangesAsync(
        SaveChangesCompletedEventData eventData,
        int result,
        CancellationToken cancellationToken = default)
    {
        if (_pendingSnapshots.Count == 0)
        {
            return result;
        }

        var snapshots = _pendingSnapshots.ToList();
        _pendingSnapshots.Clear();

        foreach (var pending in snapshots)
        {
            var rawId = GetColumn(pending.Entry, IdColumn, original: false);
            var entityId = rawId switch
            {
                Guid id => id,
                string text when Guid.TryParse(text, out var parsed) => parsed,
                _ => Guid.Empty
            };
            var newJson = pending.Operation == CompensationSnapshotOperationType.Delete ? null : Serialize(pending.Entry, original: false);

            await CrudCompensationSnapshotWriter.AddAsync(
                _ctx.Db,
                _ctx.Correlation,
                pending.Table.TenantId,
                pending.Table.ApplicationId,
                pending.Table.TableName,
                pending.Operation,
                entityId,
                pending.OldJson,
                newJson,
                cancellationToken);
        }

        return result;
    }

    public override void SaveChangesFailed(DbContextErrorEventData eventData)
    {
        _pendingSnapshots.Clear();

        base.SaveChangesFailed(eventData);
    }

    public override Task SaveChangesFailedAsync(DbContextErrorEventData eventData, CancellationToken cancellationToken = default)
    {
        _pendingSnapshots.Clear();

        return base.SaveChangesFailedAsync(eventData, cancellationToken);
    }

    private async Task EnlistInMainTransactionAsync(DbContext context, CancellationToken cancellationToken)
    {
        var mainDatabase = _ctx.Db.Database;
        var mainTransaction = mainDatabase.CurrentTransaction ?? await mainDatabase.BeginTransactionAsync(cancellationToken);
        var dbTransaction = mainTransaction.GetDbTransaction();

        if (context.Database.CurrentTransaction?.GetDbTransaction() == dbTransaction)
        {
            return;
        }

        _ = await context.Database.UseTransactionAsync(dbTransaction, cancellationToken);
    }

    private async Task<CrudTableInfo?> GetCrudTableAsync(EntityEntry entry, CancellationToken cancellationToken)
    {
        var schema = entry.Metadata.GetSchema() ?? string.Empty;
        var tableName = entry.Metadata.GetTableName() ?? string.Empty;
        var key = $"{schema}.{tableName}";

        if (_crudTables.TryGetValue(key, out var cached))
        {
            return cached;
        }

        CrudTableInfo? info = null;

        if (schema.StartsWith("t_", StringComparison.OrdinalIgnoreCase))
        {
            var candidates = await _ctx.Db.DomainCruds
                .AsNoTracking()
                .Where(c => c.TableName == tableName)
                .Select(c => new { c.ApplicationId, c.TenantId, c.Compensatible })
                .ToListAsync(cancellationToken);

            var match = candidates.FirstOrDefault(c =>
                string.Equals(CrudSchemaHelper.ResolveSchema(c.ApplicationId, c.TenantId), schema, StringComparison.OrdinalIgnoreCase));

            if (match is not null)
            {
                info = new CrudTableInfo(tableName, match.ApplicationId, match.TenantId, match.Compensatible);
            }
        }

        _crudTables[key] = info;

        return info;
    }

    private void StampInsert(EntityEntry entry, DateTime now)
    {
        var correlation = _ctx.Correlation;

        var currentId = GetColumn(entry, IdColumn, original: false);

        if (FindProperty(entry, IdColumn) is not null && (currentId is null || currentId is Guid id && id == Guid.Empty || currentId is string text && text.Length == 0))
        {
            SetColumn(entry, IdColumn, GuidGenerator.New());
        }

        SetColumn(entry, "CORRELATION_ID", correlation?.CorrelationId);

        var tenantId = GetColumn(entry, "TENANT_ID", original: false);

        if (tenantId is null || tenantId is Guid currentTenant && currentTenant == Guid.Empty)
        {
            SetColumn(entry, "TENANT_ID", correlation?.TenantId);
        }

        SetColumn(entry, "ACTIVE", true);
        SetColumn(entry, DeletedColumn, false);
        SetColumn(entry, "CREATED_BY", correlation?.User?.Id);
        SetDate(entry, "CREATED", now);
        SetTime(entry, "CREATED_TIME", now);
    }

    private void StampUpdate(EntityEntry entry, DateTime now)
    {
        SetColumn(entry, "UPDATED_BY", _ctx.Correlation?.User?.Id);
        SetDate(entry, "UPDATED", now);
        SetTime(entry, "UPDATED_TIME", now);
    }

    private static void SetDeleted(EntityEntry entry)
    {
        var property = FindProperty(entry, DeletedColumn);

        if (property is null)
        {
            return;
        }

        var type = Nullable.GetUnderlyingType(property.Metadata.ClrType) ?? property.Metadata.ClrType;

        property.CurrentValue = type == typeof(bool) ? true : Convert.ChangeType(1, type);
    }

    private static void SetDate(EntityEntry entry, string column, DateTime now)
    {
        var property = FindProperty(entry, column);

        if (property is null)
        {
            return;
        }

        var type = Nullable.GetUnderlyingType(property.Metadata.ClrType) ?? property.Metadata.ClrType;

        property.CurrentValue = type == typeof(DateOnly) ? DateOnly.FromDateTime(now)
            : type == typeof(DateTime) ? now.Date
            : type == typeof(string) ? now.ToString("yyyy-MM-dd")
            : property.CurrentValue;
    }

    private static void SetTime(EntityEntry entry, string column, DateTime now)
    {
        var property = FindProperty(entry, column);

        if (property is null)
        {
            return;
        }

        var type = Nullable.GetUnderlyingType(property.Metadata.ClrType) ?? property.Metadata.ClrType;

        property.CurrentValue = type == typeof(TimeOnly) ? TimeOnly.FromDateTime(now)
            : type == typeof(TimeSpan) ? now.TimeOfDay
            : type == typeof(DateTime) ? now
            : type == typeof(string) ? now.ToString("HH:mm:ss")
            : property.CurrentValue;
    }

    private static void SetColumn(EntityEntry entry, string column, object? value)
    {
        var property = FindProperty(entry, column);

        if (property is null)
        {
            return;
        }

        var type = Nullable.GetUnderlyingType(property.Metadata.ClrType) ?? property.Metadata.ClrType;

        if (value is null)
        {
            if (!property.Metadata.IsNullable)
            {
                return;
            }

            property.CurrentValue = null;

            return;
        }

        if (type == typeof(string) && value is not string)
        {
            property.CurrentValue = value.ToString();

            return;
        }

        if (!type.IsInstanceOfType(value))
        {
            return;
        }

        property.CurrentValue = value;
    }

    private static object? GetColumn(EntityEntry entry, string column, bool original)
    {
        var property = FindProperty(entry, column);

        if (property is null)
        {
            return null;
        }

        return original ? property.OriginalValue : property.CurrentValue;
    }

    private static PropertyEntry? FindProperty(EntityEntry entry, string column) =>
        entry.Properties.FirstOrDefault(p => string.Equals(p.Metadata.GetColumnName(), column, StringComparison.OrdinalIgnoreCase));

    private static string Serialize(EntityEntry entry, bool original)
    {
        var values = new Dictionary<string, object?>(StringComparer.Ordinal);

        foreach (var property in entry.Properties)
        {
            values[property.Metadata.GetColumnName()] = original ? property.OriginalValue : property.CurrentValue;
        }

        return JsonSerializer.Serialize(values);
    }

    private sealed record CrudTableInfo(string TableName, Guid ApplicationId, Guid TenantId, bool Compensatible);

    private sealed record PendingSnapshot(EntityEntry Entry, CrudTableInfo Table, CompensationSnapshotOperationType Operation, string? OldJson);
}
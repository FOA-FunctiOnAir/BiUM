using BiUM.Bolt.Database.Entities;
using BiUM.Infrastructure.Common.Models;
using BiUM.Specialized.Database;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata;
using System;
using System.Collections.Generic;
using System.Linq;

namespace BiUM.Bolt.Database;

internal sealed record BoltApplyColumn(string Name, string? StoreType, bool Local, bool Compared);

internal sealed class BoltApplyTable
{
    public required ITable StoreTable { get; init; }

    public required string Schema { get; init; }

    public required string Name { get; init; }

    public required string KeyColumn { get; init; }

    public required IReadOnlyList<BoltApplyColumn> Columns { get; init; }

    public string? DeletedColumn { get; init; }

    public HashSet<Guid> Ids { get; } = [];

    public HashSet<Guid> DeleteIds { get; } = [];

    public IReadOnlyList<Guid> StageIds => [.. Ids.Union(DeleteIds)];
}

internal static class BoltApplyPlan
{
    public static IReadOnlyList<BoltApplyTable> Build(DbContext context, IEnumerable<BoltTransaction> transactions, string defaultSchema)
    {
        var relationalModel = context.Model.GetRelationalModel();
        var tables = new Dictionary<ITable, BoltApplyTable>();

        foreach (var transaction in transactions)
        {
            var ids = ParseIds(transaction.Ids);

            if (ids.Count == 0)
            {
                continue;
            }

            var dbSetProperty = Extensions.BoltExtensionsPropertyCache.GetOrAdd((context.GetType(), transaction.TableName), static key => key.Item1.GetProperty(key.Item2));

            if (dbSetProperty is null || !dbSetProperty.PropertyType.IsGenericType)
            {
                continue;
            }

            var entityType = context.Model.FindEntityType(dbSetProperty.PropertyType.GetGenericArguments()[0]);
            var tableName = entityType?.GetTableName();

            if (entityType is null || tableName is null)
            {
                continue;
            }

            var storeTable = relationalModel.FindTable(tableName, entityType.GetSchema());

            if (storeTable is null)
            {
                continue;
            }

            if (!tables.TryGetValue(storeTable, out var applyTable))
            {
                applyTable = CreateTable(context, storeTable, entityType, defaultSchema);
                tables[storeTable] = applyTable;
            }

            (transaction.Delete ? applyTable.DeleteIds : applyTable.Ids).UnionWith(ids);
        }

        return Order([.. tables.Values]);
    }

    internal static IReadOnlyList<BoltApplyTable> Order(IReadOnlyList<BoltApplyTable> tables)
    {
        var byStoreTable = tables.ToDictionary(t => t.StoreTable);
        var principals = tables.ToDictionary(
            t => t,
            t => t.StoreTable.ForeignKeyConstraints
                .Select(fk => fk.PrincipalTable)
                .Where(p => p != t.StoreTable && byStoreTable.ContainsKey(p))
                .Select(p => byStoreTable[p])
                .ToHashSet());

        var result = new List<BoltApplyTable>(tables.Count);
        var remaining = tables.OrderBy(t => t.Schema, StringComparer.Ordinal).ThenBy(t => t.Name, StringComparer.Ordinal).ToList();

        while (remaining.Count > 0)
        {
            var ready = remaining.FirstOrDefault(t => principals[t].All(result.Contains)) ?? remaining[0];

            result.Add(ready);
            remaining.Remove(ready);
        }

        return result;
    }

    private static BoltApplyTable CreateTable(DbContext context, ITable storeTable, IEntityType entityType, string defaultSchema)
    {
        var storeObject = StoreObjectIdentifier.Table(storeTable.Name, storeTable.Schema);
        var keyProperties = entityType.FindPrimaryKey()?.Properties;

        if (keyProperties is not { Count: 1 })
        {
            throw new InvalidOperationException($"Bolt apply needs a single key column on table {storeTable.Name}.");
        }

        var keyColumn = keyProperties[0].GetColumnName(storeObject)!;

        var localPropertyNames = storeTable.EntityTypeMappings
            .SelectMany(m => BoltLocalProperties.Get(m.TypeBase.ClrType))
            .Select(p => p.Name)
            .ToHashSet(StringComparer.Ordinal);

        var columns = storeTable.Columns
            .Select(column =>
            {
                var propertyNames = column.PropertyMappings.Select(m => m.Property.Name).ToList();
                var isKey = string.Equals(column.Name, keyColumn, StringComparison.Ordinal);
                var isLocal = propertyNames.Any(localPropertyNames.Contains);
                var isIgnored = propertyNames.Any(BoltEntityComparer.IgnoredProperties.Contains);

                return new BoltApplyColumn(column.Name, column.StoreType, isLocal, !isKey && !isLocal && !isIgnored);
            })
            .ToList();

        string? deletedColumn = null;

        if (typeof(IBaseEntity).IsAssignableFrom(entityType.ClrType) && context is not BaseDbContext { HardDeleteEnabled: true })
        {
            deletedColumn = entityType.FindProperty(nameof(IBaseEntity.Deleted))?.GetColumnName(storeObject);
        }

        return new BoltApplyTable
        {
            StoreTable = storeTable,
            Schema = storeTable.Schema ?? defaultSchema,
            Name = storeTable.Name,
            KeyColumn = keyColumn,
            Columns = columns,
            DeletedColumn = deletedColumn
        };
    }

    private static HashSet<Guid> ParseIds(string? ids)
    {
        var result = new HashSet<Guid>();

        if (string.IsNullOrWhiteSpace(ids))
        {
            return result;
        }

        foreach (var part in ids.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (Guid.TryParse(part, out var id) && id != Guid.Empty)
            {
                result.Add(id);
            }
        }

        return result;
    }
}
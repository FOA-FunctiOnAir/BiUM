using BiUM.Bolt.Database;
using BiUM.Contract.Models.Api;
using BiUM.Infrastructure.Common.Models;
using BiUM.Specialized.Database;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace BiUM.Bolt.Services;

public static class BoltCompareEngine
{
    public const int MaxEntriesPerItem = 500;

    private const string ParentIdProperty = "ParentId";
    private const string DeletedProperty = "Deleted";

    private static readonly MethodInfo FindBoltOnlyMethod = typeof(BoltCompareEngine).GetMethod(nameof(FindBoltOnlyCoreAsync), BindingFlags.NonPublic | BindingFlags.Static)!;
    private static readonly MethodInfo CollectSubtreeMethod = typeof(BoltCompareEngine).GetMethod(nameof(CollectBoltSubtreeCoreAsync), BindingFlags.NonPublic | BindingFlags.Static)!;

    public static string BuildKey(string source, Guid rootId)
    {
        return $"{source}:{rootId:N}";
    }

    public static async Task<(BoltCompareItemDto? Item, string? RootTable)> CompareAsync(IBoltPushSource source, Guid rootId, CancellationToken cancellationToken)
    {
        using var dryRun = BoltDryRunScope.Begin(rootId);

        ApiResponse response;

        try
        {
            response = await source.PushAsync(rootId, cancellationToken);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return (CreateErrorItem(source, rootId, dryRun, ex.Message), dryRun.RootTable);
        }

        if (!response.Success)
        {
            return (CreateErrorItem(source, rootId, dryRun, string.Join(", ", response.Messages.Select(m => m.Message))), dryRun.RootTable);
        }

        var changes = dryRun.Changes;

        if (changes.Count == 0)
        {
            return (null, dryRun.RootTable);
        }

        var rootChange = changes.FirstOrDefault(c => c.RowId == rootId && c.Table == dryRun.RootTable);
        var kind = rootChange?.Kind switch
        {
            BoltDryRunChangeKinds.Add => BoltCompareKinds.New,
            BoltDryRunChangeKinds.Delete or BoltDryRunChangeKinds.Tombstone => BoltCompareKinds.Deleted,
            _ => BoltCompareKinds.Changed
        };

        var entries = changes
            .OrderBy(c => c.Order)
            .ThenBy(c => c.Table, StringComparer.Ordinal)
            .Select(c => new BoltCompareEntryDto
            {
                Order = c.Order,
                Table = c.Table,
                RowId = c.RowId,
                Kind = c.Kind,
                Dependency = dryRun.RootOrder is { } rootOrder && c.Order < rootOrder && c.RowId != rootId,
                Columns = [.. c.Columns.Select(x => new BoltCompareColumnDto { Name = x.Name, DevValue = x.DevValue, BoltValue = x.BoltValue })]
            })
            .ToList();

        return (new BoltCompareItemDto
        {
            Key = BuildKey(source.Name, rootId),
            Source = source.Name,
            SourceOrder = source.Order,
            RootId = rootId,
            RootName = dryRun.RootName,
            RootTable = dryRun.RootTable,
            Kind = kind,
            Tables = string.Join(", ", entries.Select(e => e.Table).Distinct(StringComparer.Ordinal)),
            ChangeCount = entries.Count,
            DependencyCount = entries.Count(e => e.Dependency),
            Truncated = entries.Count > MaxEntriesPerItem,
            Entries = [.. entries.Take(MaxEntriesPerItem)]
        }, dryRun.RootTable);
    }

    public static async Task<IReadOnlyList<BoltCompareItemDto>> FindBoltOnlyAsync(IServiceProvider serviceProvider, IBoltPushSource source, string rootTable, CancellationToken cancellationToken)
    {
        if (ResolveEntityType(serviceProvider, rootTable) is not { } entityType)
        {
            return [];
        }

        var bolt = (DbContext)serviceProvider.GetRequiredService<IBaseBoltDbContext>();
        var main = (DbContext)serviceProvider.GetRequiredService<IDbContext>();
        var task = (Task<List<(Guid Id, string? Name)>>)FindBoltOnlyMethod.MakeGenericMethod(entityType).Invoke(null, [bolt, main, cancellationToken])!;
        var rows = await task;

        return [.. rows.Select(row => new BoltCompareItemDto
        {
            Key = BuildKey(source.Name, row.Id),
            Source = source.Name,
            SourceOrder = source.Order,
            RootId = row.Id,
            RootName = row.Name,
            RootTable = rootTable,
            Kind = BoltCompareKinds.BoltOnly,
            Tables = rootTable,
            ChangeCount = 1,
            Entries = [new BoltCompareEntryDto { Order = 1, Table = rootTable, RowId = row.Id, Kind = BoltDryRunChangeKinds.Delete }]
        })];
    }

    public static async Task<IReadOnlyList<Guid>> CollectBoltSubtreeAsync(IServiceProvider serviceProvider, string rootTable, Guid rootId, CancellationToken cancellationToken)
    {
        if (ResolveEntityType(serviceProvider, rootTable) is not { } entityType)
        {
            return [rootId];
        }

        var bolt = (DbContext)serviceProvider.GetRequiredService<IBaseBoltDbContext>();
        var task = (Task<List<Guid>>)CollectSubtreeMethod.MakeGenericMethod(entityType).Invoke(null, [bolt, rootId, cancellationToken])!;

        return await task;
    }

    public static string ToText(BoltCompareItemDto item)
    {
        var builder = new StringBuilder();

        if (!string.IsNullOrEmpty(item.Error))
        {
            builder.AppendLine(item.Error);
        }

        foreach (var entry in item.Entries)
        {
            builder.Append('[').Append(entry.Kind).Append("] ").Append(entry.Table).Append(' ').Append(entry.RowId);

            if (entry.Dependency)
            {
                builder.Append(" (dependency)");
            }

            builder.AppendLine();

            foreach (var column in entry.Columns)
            {
                builder.Append("    ").Append(column.Name).Append(": dev = ").Append(column.DevValue ?? "null").Append(" | bolt = ").Append(column.BoltValue ?? "null").AppendLine();
            }
        }

        if (item.Truncated)
        {
            builder.Append("… (").Append(item.ChangeCount - item.Entries.Count).AppendLine(" more)");
        }

        return builder.ToString().TrimEnd();
    }

    private static BoltCompareItemDto CreateErrorItem(IBoltPushSource source, Guid rootId, BoltDryRunScope dryRun, string error)
    {
        return new BoltCompareItemDto
        {
            Key = BuildKey(source.Name, rootId),
            Source = source.Name,
            SourceOrder = source.Order,
            RootId = rootId,
            RootName = dryRun.RootName,
            RootTable = dryRun.RootTable,
            Kind = BoltCompareKinds.Error,
            Error = error
        };
    }

    private static Type? ResolveEntityType(IServiceProvider serviceProvider, string table)
    {
        var bolt = serviceProvider.GetService<IBaseBoltDbContext>();
        var property = bolt?.GetType().GetProperty(table);

        if (property?.PropertyType is not { IsGenericType: true } propertyType || propertyType.GetGenericTypeDefinition() != typeof(DbSet<>))
        {
            return null;
        }

        var entityType = propertyType.GetGenericArguments()[0];

        return typeof(IEntity).IsAssignableFrom(entityType) ? entityType : null;
    }

    private static async Task<List<(Guid Id, string? Name)>> FindBoltOnlyCoreAsync<TEntity>(DbContext bolt, DbContext main, CancellationToken cancellationToken)
        where TEntity : class, IEntity
    {
        IQueryable<TEntity> query = bolt.Set<TEntity>().IgnoreQueryFilters().AsNoTracking();

        if (typeof(IBaseEntity).IsAssignableFrom(typeof(TEntity)))
        {
            query = query.Where(x => !EF.Property<bool>(x, DeletedProperty));
        }

        if (bolt.Model.FindEntityType(typeof(TEntity))?.FindProperty(ParentIdProperty)?.ClrType == typeof(Guid?))
        {
            query = query.Where(x => EF.Property<Guid?>(x, ParentIdProperty) == null);
        }

        var boltIds = await query.Select(x => x.Id).ToListAsync(cancellationToken);
        var missing = new List<Guid>();

        foreach (var chunk in boltIds.Chunk(Database.Extensions.ExistingRowsQueryChunkSize))
        {
            var existing = await main.Set<TEntity>().IgnoreQueryFilters().AsNoTracking()
                .Where(x => chunk.Contains(x.Id))
                .Select(x => x.Id)
                .ToListAsync(cancellationToken);

            missing.AddRange(chunk.Except(existing));
        }

        var result = new List<(Guid Id, string? Name)>(missing.Count);

        foreach (var chunk in missing.Chunk(Database.Extensions.ExistingRowsQueryChunkSize))
        {
            var rows = await bolt.Set<TEntity>().IgnoreQueryFilters().AsNoTracking().Where(x => chunk.Contains(x.Id)).ToListAsync(cancellationToken);

            result.AddRange(rows.Select(row => (row.Id, BoltDryRunScope.ReadName(row))));
        }

        return result;
    }

    private static async Task<List<Guid>> CollectBoltSubtreeCoreAsync<TEntity>(DbContext bolt, Guid rootId, CancellationToken cancellationToken)
        where TEntity : class, IEntity
    {
        if (bolt.Model.FindEntityType(typeof(TEntity))?.FindProperty(ParentIdProperty)?.ClrType != typeof(Guid?))
        {
            return [rootId];
        }

        var links = await bolt.Set<TEntity>().IgnoreQueryFilters().AsNoTracking()
            .Select(x => new { x.Id, ParentId = EF.Property<Guid?>(x, ParentIdProperty) })
            .ToListAsync(cancellationToken);

        var childrenByParent = links.Where(x => x.ParentId.HasValue).ToLookup(x => x.ParentId!.Value, x => x.Id);
        var result = new List<Guid> { rootId };
        var queue = new Queue<Guid>();

        queue.Enqueue(rootId);

        while (queue.Count > 0)
        {
            foreach (var child in childrenByParent[queue.Dequeue()])
            {
                result.Add(child);
                queue.Enqueue(child);
            }
        }

        return result;
    }
}
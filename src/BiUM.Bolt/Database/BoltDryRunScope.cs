using BiUM.Infrastructure.Common.Models;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;

namespace BiUM.Bolt.Database;

public static class BoltDryRunChangeKinds
{
    public const string Add = "Add";
    public const string Update = "Update";
    public const string Delete = "Delete";
    public const string Tombstone = "Tombstone";
}

public sealed record BoltColumnDifference(string Name, string? DevValue, string? BoltValue);

public sealed record BoltDryRunChange(int Order, string Table, Guid RowId, string Kind, IReadOnlyList<BoltColumnDifference> Columns);

public sealed class BoltDryRunScope : IDisposable
{
    private static readonly AsyncLocal<BoltDryRunScope?> CurrentScope = new();
    private static readonly string[] NameProperties = ["Code", "Name", "Path", "Title"];

    private readonly BoltDryRunScope? _previous;
    private readonly List<BoltDryRunChange> _changes = [];
    private readonly Lock _gate = new();

    private BoltDryRunScope(Guid rootId)
    {
        RootId = rootId;
        _previous = CurrentScope.Value;
        CurrentScope.Value = this;
    }

    public static BoltDryRunScope? Current => CurrentScope.Value;

    public static bool IsActive => CurrentScope.Value is not null;

    public Guid RootId { get; }

    public string? RootTable { get; private set; }

    public int? RootOrder { get; private set; }

    public string? RootName { get; private set; }

    public IReadOnlyList<BoltDryRunChange> Changes
    {
        get
        {
            lock (_gate)
            {
                return [.. _changes];
            }
        }
    }

    public static BoltDryRunScope Begin(Guid rootId)
    {
        return new BoltDryRunScope(rootId);
    }

    public static string? ReadName(object? entity)
    {
        if (entity is null)
        {
            return null;
        }

        foreach (var propertyName in NameProperties)
        {
            if (entity.GetType().GetProperty(propertyName)?.GetValue(entity) is string { Length: > 0 } value)
            {
                return value;
            }
        }

        return null;
    }

    public void ObserveRoot(int order, string table, IEntity entity)
    {
        if (entity.Id != RootId || RootTable is not null)
        {
            return;
        }

        RootTable = table;
        RootOrder = order;
        RootName = ReadName(entity);
    }

    public void ObserveRoot(int order, string table, IEnumerable<Guid> ids)
    {
        if (RootTable is not null || !ids.Contains(RootId))
        {
            return;
        }

        RootTable = table;
        RootOrder = order;
    }

    public void Add(BoltDryRunChange change)
    {
        lock (_gate)
        {
            if (_changes.Any(c => c.Table == change.Table && c.RowId == change.RowId))
            {
                return;
            }

            _changes.Add(change);
        }
    }

    public void Dispose()
    {
        CurrentScope.Value = _previous;
    }
}
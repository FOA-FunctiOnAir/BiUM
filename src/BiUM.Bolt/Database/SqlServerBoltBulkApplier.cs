using Microsoft.Data.SqlClient;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace BiUM.Bolt.Database;

internal sealed class SqlServerBoltBulkApplier : IBoltBulkApplier
{
    private readonly SqlConnection _localConnection;
    private readonly Func<SqlTransaction?> _localTransaction;
    private readonly SqlConnection _boltConnection;
    private readonly Func<SqlTransaction?> _boltTransaction;

    public SqlServerBoltBulkApplier(
        SqlConnection localConnection,
        Func<SqlTransaction?> localTransaction,
        SqlConnection boltConnection,
        Func<SqlTransaction?> boltTransaction)
    {
        _localConnection = localConnection;
        _localTransaction = localTransaction;
        _boltConnection = boltConnection;
        _boltTransaction = boltTransaction;
    }

    public Task CreateStageAsync(BoltApplyTable table, string stage, CancellationToken cancellationToken)
    {
        return ExecuteAsync(SqlServerBoltSql.CreateStage(table, stage), cancellationToken);
    }

    public async Task StageAsync(BoltApplyTable table, string stage, IReadOnlyCollection<Guid> ids, CancellationToken cancellationToken)
    {
        await using var command = new SqlCommand(SqlServerBoltSql.SelectSource(table, ids), _boltConnection, _boltTransaction())
        {
            CommandTimeout = 0
        };

        await using var reader = await command.ExecuteReaderAsync(cancellationToken);

        using var bulkCopy = new SqlBulkCopy(_localConnection, SqlBulkCopyOptions.KeepIdentity, _localTransaction())
        {
            DestinationTableName = SqlServerBoltSql.Stage(stage),
            BulkCopyTimeout = 0,
            EnableStreaming = true
        };

        foreach (var column in table.Columns)
        {
            _ = bulkCopy.ColumnMappings.Add(column.Name, column.Name);
        }

        await bulkCopy.WriteToServerAsync(reader, cancellationToken);
    }

    public Task<int> DeleteMissingAsync(BoltApplyTable table, string stage, IReadOnlyCollection<Guid> ids, CancellationToken cancellationToken)
    {
        return ExecuteAsync(SqlServerBoltSql.DeleteMissing(table, stage, ids), cancellationToken);
    }

    public Task<int> UpsertAsync(BoltApplyTable table, string stage, CancellationToken cancellationToken)
    {
        return ExecuteAsync(SqlServerBoltSql.Merge(table, stage), cancellationToken);
    }

    public Task DropStageAsync(string stage, CancellationToken cancellationToken)
    {
        return ExecuteAsync(SqlServerBoltSql.DropStage(stage), cancellationToken);
    }

    private async Task<int> ExecuteAsync(string sql, CancellationToken cancellationToken)
    {
        await using var command = new SqlCommand(sql, _localConnection, _localTransaction())
        {
            CommandTimeout = 0
        };

        return await command.ExecuteNonQueryAsync(cancellationToken);
    }
}

internal static class SqlServerBoltSql
{
    public static string Quote(string name)
    {
        return "[" + name.Replace("]", "]]") + "]";
    }

    public static string Stage(string stage)
    {
        return Quote("#" + stage);
    }

    public static string CreateStage(BoltApplyTable table, string stage)
    {
        return $"SELECT TOP (0) {Columns(table, null)} INTO {Stage(stage)} FROM {Table(table)}";
    }

    public static string SelectSource(BoltApplyTable table, IEnumerable<Guid> ids)
    {
        return $"SELECT {Columns(table, null)} FROM {Table(table)} WHERE {Quote(table.KeyColumn)} IN ({BoltBulkApply.IdList(ids)})";
    }

    public static string Merge(BoltApplyTable table, string stage)
    {
        var key = Quote(table.KeyColumn);
        var updated = table.Columns.Where(c => !c.Local && !BoltBulkApply.IsKey(table, c)).ToList();
        var compared = table.Columns.Where(c => c.Compared).ToList();
        var merge = $"MERGE INTO {Table(table)} AS t USING {Stage(stage)} AS s ON t.{key} = s.{key} ";

        if (updated.Count > 0 && compared.Count > 0)
        {
            var source = string.Join(", ", compared.Select(c => Comparable("s", c)));
            var target = string.Join(", ", compared.Select(c => Comparable("t", c)));
            var set = string.Join(", ", updated.Select(c => $"t.{Quote(c.Name)} = s.{Quote(c.Name)}"));

            merge += $"WHEN MATCHED AND EXISTS (SELECT {source} EXCEPT SELECT {target}) THEN UPDATE SET {set} ";
        }

        return merge + $"WHEN NOT MATCHED BY TARGET THEN INSERT ({Columns(table, null)}) VALUES ({Columns(table, "s")});";
    }

    public static string DeleteMissing(BoltApplyTable table, string stage, IEnumerable<Guid> ids)
    {
        var key = Quote(table.KeyColumn);
        var filter = $"t.{key} IN ({BoltBulkApply.IdList(ids)}) AND NOT EXISTS (SELECT 1 FROM {Stage(stage)} AS s WHERE s.{key} = t.{key})";

        return table.DeletedColumn is { } deleted
            ? $"UPDATE t SET t.{Quote(deleted)} = 1 FROM {Table(table)} AS t WHERE {filter} AND t.{Quote(deleted)} = 0"
            : $"DELETE t FROM {Table(table)} AS t WHERE {filter}";
    }

    public static string DropStage(string stage)
    {
        return $"IF OBJECT_ID(N'tempdb..#{stage}') IS NOT NULL DROP TABLE {Stage(stage)}";
    }

    private static string Table(BoltApplyTable table)
    {
        return $"{Quote(table.Schema)}.{Quote(table.Name)}";
    }

    private static string Columns(BoltApplyTable table, string? alias)
    {
        var prefix = alias is null ? string.Empty : alias + ".";

        return string.Join(", ", table.Columns.Select(c => prefix + Quote(c.Name)));
    }

    private static string Comparable(string alias, BoltApplyColumn column)
    {
        var expression = $"{alias}.{Quote(column.Name)}";

        return column.StoreType?.ToLowerInvariant() switch
        {
            "xml" or "text" or "ntext" => $"CAST({expression} AS nvarchar(max))",
            "image" => $"CAST({expression} AS varbinary(max))",
            _ => expression
        };
    }
}
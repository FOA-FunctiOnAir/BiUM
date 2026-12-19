using Npgsql;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace BiUM.Bolt.Database;

internal sealed class NpgsqlBoltBulkApplier : IBoltBulkApplier
{
    private readonly NpgsqlConnection _localConnection;
    private readonly NpgsqlConnection _boltConnection;

    public NpgsqlBoltBulkApplier(NpgsqlConnection localConnection, NpgsqlConnection boltConnection)
    {
        _localConnection = localConnection;
        _boltConnection = boltConnection;
    }

    public Task CreateStageAsync(BoltApplyTable table, string stage, CancellationToken cancellationToken)
    {
        return ExecuteAsync(NpgsqlBoltSql.CreateStage(table, stage), cancellationToken);
    }

    public async Task StageAsync(BoltApplyTable table, string stage, IReadOnlyCollection<Guid> ids, CancellationToken cancellationToken)
    {
        await using var source = await _boltConnection.BeginRawBinaryCopyAsync(NpgsqlBoltSql.CopyOut(table, ids), cancellationToken);
        await using var target = await _localConnection.BeginRawBinaryCopyAsync(NpgsqlBoltSql.CopyIn(table, stage), cancellationToken);

        try
        {
            await source.CopyToAsync(target, cancellationToken);
        }
        catch
        {
            target.Cancel();

            throw;
        }
    }

    public Task<int> DeleteMissingAsync(BoltApplyTable table, string stage, IReadOnlyCollection<Guid> ids, CancellationToken cancellationToken)
    {
        return ExecuteAsync(NpgsqlBoltSql.DeleteMissing(table, stage, ids), cancellationToken);
    }

    public Task<int> UpsertAsync(BoltApplyTable table, string stage, CancellationToken cancellationToken)
    {
        return ExecuteAsync(NpgsqlBoltSql.Upsert(table, stage), cancellationToken);
    }

    public Task DropStageAsync(string stage, CancellationToken cancellationToken)
    {
        return ExecuteAsync(NpgsqlBoltSql.DropStage(stage), cancellationToken);
    }

    private async Task<int> ExecuteAsync(string sql, CancellationToken cancellationToken)
    {
        await using var command = new NpgsqlCommand(sql, _localConnection)
        {
            CommandTimeout = 0
        };

        return await command.ExecuteNonQueryAsync(cancellationToken);
    }
}

internal static class NpgsqlBoltSql
{
    public static string Quote(string name)
    {
        return "\"" + name.Replace("\"", "\"\"") + "\"";
    }

    public static string CreateStage(BoltApplyTable table, string stage)
    {
        return $"CREATE TEMP TABLE {Quote(stage)} ON COMMIT DROP AS SELECT {Columns(table, null)} FROM {Table(table)} WITH NO DATA";
    }

    public static string CopyOut(BoltApplyTable table, IEnumerable<Guid> ids)
    {
        return $"COPY (SELECT {Columns(table, null)} FROM {Table(table)} WHERE {Quote(table.KeyColumn)} IN ({BoltBulkApply.IdList(ids)})) TO STDOUT (FORMAT BINARY)";
    }

    public static string CopyIn(BoltApplyTable table, string stage)
    {
        return $"COPY {Quote(stage)} ({Columns(table, null)}) FROM STDIN (FORMAT BINARY)";
    }

    public static string Upsert(BoltApplyTable table, string stage)
    {
        var columns = Columns(table, null);
        var insert = $"INSERT INTO {Table(table)} AS t ({columns}) SELECT {columns} FROM {Quote(stage)} ON CONFLICT ({Quote(table.KeyColumn)}) ";
        var updated = table.Columns.Where(c => !c.Local && !BoltBulkApply.IsKey(table, c)).ToList();
        var compared = table.Columns.Where(c => c.Compared).ToList();

        if (updated.Count == 0 || compared.Count == 0)
        {
            return insert + "DO NOTHING";
        }

        var set = string.Join(", ", updated.Select(c => $"{Quote(c.Name)} = EXCLUDED.{Quote(c.Name)}"));
        var target = string.Join(", ", compared.Select(c => Comparable("t", c)));
        var source = string.Join(", ", compared.Select(c => Comparable("EXCLUDED", c)));

        return insert + $"DO UPDATE SET {set} WHERE ({target}) IS DISTINCT FROM ({source})";
    }

    public static string DeleteMissing(BoltApplyTable table, string stage, IEnumerable<Guid> ids)
    {
        var key = Quote(table.KeyColumn);
        var filter = $"t.{key} IN ({BoltBulkApply.IdList(ids)}) AND NOT EXISTS (SELECT 1 FROM {Quote(stage)} AS s WHERE s.{key} = t.{key})";

        return table.DeletedColumn is { } deleted
            ? $"UPDATE {Table(table)} AS t SET {Quote(deleted)} = TRUE WHERE {filter} AND t.{Quote(deleted)} = FALSE"
            : $"DELETE FROM {Table(table)} AS t WHERE {filter}";
    }

    public static string DropStage(string stage)
    {
        return $"DROP TABLE IF EXISTS pg_temp.{Quote(stage)}";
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

        return column.StoreType?.ToLowerInvariant() is "json" or "xml" ? expression + "::text" : expression;
    }
}
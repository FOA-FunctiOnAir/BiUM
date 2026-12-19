using Microsoft.Extensions.Logging;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace BiUM.Bolt.Database;

internal interface IBoltBulkApplier
{
    Task CreateStageAsync(BoltApplyTable table, string stage, CancellationToken cancellationToken);

    Task StageAsync(BoltApplyTable table, string stage, IReadOnlyCollection<Guid> ids, CancellationToken cancellationToken);

    Task<int> DeleteMissingAsync(BoltApplyTable table, string stage, IReadOnlyCollection<Guid> ids, CancellationToken cancellationToken);

    Task<int> UpsertAsync(BoltApplyTable table, string stage, CancellationToken cancellationToken);

    Task DropStageAsync(string stage, CancellationToken cancellationToken);
}

internal static class BoltBulkApply
{
    public const int IdChunkSize = 1000;

    public static string NewRunKey()
    {
        return Guid.NewGuid().ToString("N")[..12];
    }

    public static string StageName(string runKey, int index)
    {
        return $"bolt_{runKey}_{index}";
    }

    public static async Task<IReadOnlyDictionary<BoltApplyTable, string>> StageAsync(
        IBoltBulkApplier applier,
        IReadOnlyList<BoltApplyTable> tables,
        string runKey,
        ICollection<string> createdStages,
        CancellationToken cancellationToken)
    {
        var stages = new Dictionary<BoltApplyTable, string>();

        for (var i = 0; i < tables.Count; i++)
        {
            var table = tables[i];
            var stage = StageName(runKey, i);

            createdStages.Add(stage);

            await applier.CreateStageAsync(table, stage, cancellationToken);

            foreach (var chunk in table.StageIds.Chunk(IdChunkSize))
            {
                await applier.StageAsync(table, stage, chunk, cancellationToken);
            }

            stages[table] = stage;
        }

        return stages;
    }

    public static async Task<int> MergeAsync(
        IBoltBulkApplier applier,
        IReadOnlyList<BoltApplyTable> tables,
        IReadOnlyDictionary<BoltApplyTable, string> stages,
        CancellationToken cancellationToken)
    {
        var affected = 0;

        for (var i = tables.Count - 1; i >= 0; i--)
        {
            var table = tables[i];

            foreach (var chunk in table.DeleteIds.Chunk(IdChunkSize))
            {
                affected += await applier.DeleteMissingAsync(table, stages[table], chunk, cancellationToken);
            }
        }

        foreach (var table in tables)
        {
            affected += await applier.UpsertAsync(table, stages[table], cancellationToken);
        }

        return affected;
    }

    public static async Task DropStagesAsync(IBoltBulkApplier applier, IEnumerable<string> stages, ILogger logger)
    {
        foreach (var stage in stages)
        {
            try
            {
                await applier.DropStageAsync(stage, CancellationToken.None);
            }
            catch (Exception ex)
            {
                logger.LogWarning(ex, "Bolt stage table {Stage} could not be dropped.", stage);
            }
        }
    }

    internal static string IdList(IEnumerable<Guid> ids)
    {
        return string.Join(", ", ids.Select(id => $"'{id:D}'"));
    }

    internal static bool IsKey(BoltApplyTable table, BoltApplyColumn column)
    {
        return string.Equals(table.KeyColumn, column.Name, StringComparison.Ordinal);
    }
}
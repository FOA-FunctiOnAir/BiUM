using System;
using System.Collections.Generic;
using System.Data.Common;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace BiUM.Bolt.Database;

public sealed class BoltSchemaMismatchException : Exception
{
    private const int MaxListed = 50;

    public BoltSchemaMismatchException(IReadOnlyList<string> differences)
        : base("Bolt schema differs from the local database: " + string.Join("; ", differences.Take(MaxListed)) + (differences.Count > MaxListed ? $"; … ({differences.Count} differences)" : string.Empty))
    {
        Differences = differences;
    }

    public IReadOnlyList<string> Differences { get; }
}

internal static class BoltSchemaCheck
{
    public static async Task<IReadOnlyDictionary<string, string>> ReadColumnsAsync(
        DbConnection connection,
        DbTransaction? transaction,
        IReadOnlyList<BoltApplyTable> tables,
        CancellationToken cancellationToken)
    {
        var result = new Dictionary<string, string>(StringComparer.Ordinal);

        if (tables.Count == 0)
        {
            return result;
        }

        await using var command = connection.CreateCommand();

        command.Transaction = transaction;
        command.CommandTimeout = 0;

        var filters = new List<string>(tables.Count);

        for (var i = 0; i < tables.Count; i++)
        {
            AddParameter(command, $"@s{i}", tables[i].Schema);
            AddParameter(command, $"@t{i}", tables[i].Name);

            filters.Add($"(TABLE_SCHEMA = @s{i} AND TABLE_NAME = @t{i})");
        }

        command.CommandText =
            "SELECT TABLE_SCHEMA, TABLE_NAME, COLUMN_NAME, DATA_TYPE, IS_NULLABLE, CHARACTER_MAXIMUM_LENGTH, NUMERIC_PRECISION, NUMERIC_SCALE " +
            "FROM INFORMATION_SCHEMA.COLUMNS WHERE " + string.Join(" OR ", filters);

        await using var reader = await command.ExecuteReaderAsync(cancellationToken);

        while (await reader.ReadAsync(cancellationToken))
        {
            var key = $"{Text(reader, 0)}.{Text(reader, 1)}.{Text(reader, 2)}";

            result[key] = $"{Text(reader, 3)}|{Text(reader, 4)}|{Text(reader, 5)}|{Text(reader, 6)}|{Text(reader, 7)}";
        }

        return result;
    }

    public static IReadOnlyList<string> Compare(
        IReadOnlyList<BoltApplyTable> tables,
        IReadOnlyDictionary<string, string> boltColumns,
        IReadOnlyDictionary<string, string> localColumns)
    {
        var differences = new List<string>();

        foreach (var table in tables)
        {
            var prefix = $"{table.Schema}.{table.Name}.";
            var bolt = boltColumns.Where(x => x.Key.StartsWith(prefix, StringComparison.Ordinal)).ToDictionary(x => x.Key, x => x.Value, StringComparer.Ordinal);
            var local = localColumns.Where(x => x.Key.StartsWith(prefix, StringComparison.Ordinal)).ToDictionary(x => x.Key, x => x.Value, StringComparer.Ordinal);

            if (bolt.Count == 0)
            {
                differences.Add($"{table.Schema}.{table.Name}: table not found in Bolt");

                continue;
            }

            if (local.Count == 0)
            {
                differences.Add($"{table.Schema}.{table.Name}: table not found locally");

                continue;
            }

            foreach (var column in bolt.Keys.Union(local.Keys).OrderBy(x => x, StringComparer.Ordinal))
            {
                var inBolt = bolt.TryGetValue(column, out var boltDefinition);
                var inLocal = local.TryGetValue(column, out var localDefinition);

                if (!inLocal)
                {
                    differences.Add($"{column}: only in Bolt");
                }
                else if (!inBolt)
                {
                    differences.Add($"{column}: only local");
                }
                else if (!string.Equals(boltDefinition, localDefinition, StringComparison.Ordinal))
                {
                    differences.Add($"{column}: Bolt {boltDefinition}, local {localDefinition}");
                }
            }
        }

        return differences;
    }

    private static void AddParameter(DbCommand command, string name, string value)
    {
        var parameter = command.CreateParameter();

        parameter.ParameterName = name;
        parameter.Value = value;

        _ = command.Parameters.Add(parameter);
    }

    private static string Text(DbDataReader reader, int ordinal)
    {
        return reader.IsDBNull(ordinal) ? string.Empty : Convert.ToString(reader.GetValue(ordinal), CultureInfo.InvariantCulture) ?? string.Empty;
    }
}
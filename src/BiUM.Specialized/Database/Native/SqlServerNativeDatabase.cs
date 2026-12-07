using BiUM.Core.Database.Native;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Logging;
using System;
using System.Collections;
using System.Collections.Generic;
using System.Data;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace BiUM.Specialized.Database.Native;

internal sealed class SqlServerNativeDatabase : INativeDatabase
{
    private static readonly TimeSpan SlowCommandThreshold = TimeSpan.FromSeconds(2);

    private readonly string _connectionString;
    private readonly bool _readOnly;
    private readonly ILogger<SqlServerNativeDatabase> _logger;

    public SqlServerNativeDatabase(string name, string connectionString, bool readOnly, ILogger<SqlServerNativeDatabase> logger)
    {
        Name = name;
        _connectionString = connectionString;
        _readOnly = readOnly;
        _logger = logger;
    }

    public string Name { get; }

    public async Task<IReadOnlyList<TResult>> QueryAsync<TResult>(NativeSqlQuery<TResult> query, CancellationToken cancellationToken)
    {
        var stopwatch = Stopwatch.StartNew();

        await using var connection = new SqlConnection(_connectionString);

        await connection.OpenAsync(cancellationToken);

        await using var transaction = _readOnly ? (SqlTransaction)await connection.BeginTransactionAsync(cancellationToken) : null;
        await using var command = CreateCommand(query, connection, transaction);

        var results = new List<TResult>();

        await using (var reader = await command.ExecuteReaderAsync(cancellationToken))
        {
            while (await reader.ReadAsync(cancellationToken))
            {
                results.Add(query.Map(reader));
            }
        }

        if (transaction is not null)
        {
            await transaction.RollbackAsync(cancellationToken);
        }

        LogIfSlow(query.GetType().Name, stopwatch.Elapsed);

        return results;
    }

    public async Task<int> ExecuteAsync(NativeSqlCommand command, CancellationToken cancellationToken)
    {
        var stopwatch = Stopwatch.StartNew();

        await using var connection = new SqlConnection(_connectionString);

        await connection.OpenAsync(cancellationToken);

        await using var transaction = _readOnly ? (SqlTransaction)await connection.BeginTransactionAsync(cancellationToken) : null;
        await using var sqlCommand = CreateCommand(command, connection, transaction);

        var affected = await sqlCommand.ExecuteNonQueryAsync(cancellationToken);

        if (transaction is not null)
        {
            await transaction.RollbackAsync(cancellationToken);
        }

        LogIfSlow(command.GetType().Name, stopwatch.Elapsed);

        return affected;
    }

    public async Task<int> BulkMergeAsync<TRow>(NativeBulkMerge<TRow> merge, IReadOnlyCollection<TRow> rows, CancellationToken cancellationToken)
    {
        EnsureWritable();

        if (rows.Count == 0)
        {
            return 0;
        }

        var stopwatch = Stopwatch.StartNew();

        var staging = $"#bulk_{Guid.NewGuid():N}";

        await using var connection = new SqlConnection(_connectionString);

        await connection.OpenAsync(cancellationToken);

        await using var transaction = (SqlTransaction)await connection.BeginTransactionAsync(cancellationToken);

        await using (var createCommand = new SqlCommand(BuildCreateStagingSql(merge, staging), connection, transaction))
        {
            await createCommand.ExecuteNonQueryAsync(cancellationToken);
        }

        using (var bulkCopy = new SqlBulkCopy(connection, SqlBulkCopyOptions.KeepIdentity, transaction))
        {
            bulkCopy.DestinationTableName = staging;
            bulkCopy.BulkCopyTimeout = 0;

            foreach (var column in merge.Columns)
            {
                bulkCopy.ColumnMappings.Add(column.Name, column.Name);
            }

            using var table = BuildDataTable(merge, rows);

            await bulkCopy.WriteToServerAsync(table, cancellationToken);
        }

        int affected;

        await using (var mergeCommand = new SqlCommand(BuildMergeSql(merge, staging), connection, transaction))
        {
            mergeCommand.CommandTimeout = 0;

            affected = await mergeCommand.ExecuteNonQueryAsync(cancellationToken);
        }

        await transaction.CommitAsync(cancellationToken);

        LogIfSlow(merge.GetType().Name, stopwatch.Elapsed);

        return affected;
    }

    public async Task<int> EnsureRangePartitionsAsync(NativeRangePartitionSet partitionSet, DateTime from, DateTime to, CancellationToken cancellationToken)
    {
        EnsureWritable();

        var periodStart = NpgsqlNativeDatabase.FloorToInterval(ToUtc(from), partitionSet.Interval);
        var end = ToUtc(to);

        await using var connection = new SqlConnection(_connectionString);

        await connection.OpenAsync(cancellationToken);

        await using var transaction = (SqlTransaction)await connection.BeginTransactionAsync(cancellationToken);

        await AcquireTransactionLockAsync(connection, transaction, $"{partitionSet.Schema}.{partitionSet.ParentTable}", cancellationToken);

        var partitioning = await GetPartitioningAsync(connection, transaction, partitionSet, cancellationToken);
        var boundaries = partitioning.Boundaries.Select(boundary => boundary.Value).ToHashSet();

        var created = 0;

        while (periodStart <= end)
        {
            if (!boundaries.Contains(periodStart))
            {
                await using var splitCommand = new SqlCommand(BuildSplitRangeSql(partitioning.Scheme, partitioning.Function, periodStart), connection, transaction);

                splitCommand.CommandTimeout = 0;

                await splitCommand.ExecuteNonQueryAsync(cancellationToken);

                _ = boundaries.Add(periodStart);
            }

            created++;
            periodStart = NpgsqlNativeDatabase.AddInterval(periodStart, partitionSet.Interval);
        }

        await transaction.CommitAsync(cancellationToken);

        return created;
    }

    public async Task<int> DropRangePartitionsBeforeAsync(NativeRangePartitionSet partitionSet, DateTime before, CancellationToken cancellationToken)
    {
        EnsureWritable();

        var threshold = ToUtc(before);

        await using var connection = new SqlConnection(_connectionString);

        await connection.OpenAsync(cancellationToken);

        await using var transaction = (SqlTransaction)await connection.BeginTransactionAsync(cancellationToken);

        await AcquireTransactionLockAsync(connection, transaction, $"{partitionSet.Schema}.{partitionSet.ParentTable}", cancellationToken);

        var partitioning = await GetPartitioningAsync(connection, transaction, partitionSet, cancellationToken);
        var expired = GetExpiredBoundaries(partitioning.Boundaries, partitionSet.Interval, threshold);

        if (expired.Count > 0)
        {
            await using (var truncateCommand = new SqlCommand(BuildTruncatePartitionsSql(partitionSet, expired.Select(boundary => boundary.PartitionNumber)), connection, transaction))
            {
                truncateCommand.CommandTimeout = 0;

                await truncateCommand.ExecuteNonQueryAsync(cancellationToken);
            }

            foreach (var boundary in expired)
            {
                await using var mergeCommand = new SqlCommand(BuildMergeRangeSql(partitioning.Function, boundary.Value), connection, transaction);

                mergeCommand.CommandTimeout = 0;

                await mergeCommand.ExecuteNonQueryAsync(cancellationToken);
            }
        }

        await transaction.CommitAsync(cancellationToken);

        return expired.Count;
    }

    private void EnsureWritable()
    {
        if (_readOnly)
        {
            throw new InvalidOperationException($"Native database {Name} is read-only.");
        }
    }

    private static async Task AcquireTransactionLockAsync(SqlConnection connection, SqlTransaction transaction, string resource, CancellationToken cancellationToken)
    {
        await using var lockCommand = new SqlCommand("DECLARE @result int; EXEC @result = sp_getapplock @Resource = @resource, @LockMode = 'Exclusive', @LockOwner = 'Transaction', @LockTimeout = -1; SELECT @result;", connection, transaction);

        lockCommand.CommandTimeout = 0;
        lockCommand.Parameters.Add(new SqlParameter("@resource", SqlDbType.NVarChar, 255) { Value = resource });

        var result = Convert.ToInt32(await lockCommand.ExecuteScalarAsync(cancellationToken), CultureInfo.InvariantCulture);

        if (result < 0)
        {
            throw new InvalidOperationException($"Could not acquire native partition lock for {resource} (sp_getapplock returned {result}).");
        }
    }

    private static async Task<SqlServerPartitioning> GetPartitioningAsync(SqlConnection connection, SqlTransaction transaction, NativeRangePartitionSet partitionSet, CancellationToken cancellationToken)
    {
        string? function = null;
        string? scheme = null;
        var boundaryOnRight = false;

        await using (var functionCommand = new SqlCommand(PartitioningSql, connection, transaction))
        {
            functionCommand.Parameters.Add(new SqlParameter("@schema", SqlDbType.NVarChar, 128) { Value = partitionSet.Schema });
            functionCommand.Parameters.Add(new SqlParameter("@table", SqlDbType.NVarChar, 128) { Value = partitionSet.ParentTable });

            await using var reader = await functionCommand.ExecuteReaderAsync(cancellationToken);

            if (await reader.ReadAsync(cancellationToken))
            {
                function = reader.GetString(0);
                scheme = reader.GetString(1);
                boundaryOnRight = reader.GetBoolean(2);
            }
        }

        if (function is null || scheme is null)
        {
            throw new InvalidOperationException($"Table {partitionSet.Schema}.{partitionSet.ParentTable} is not partitioned; create it on a RANGE RIGHT partition scheme in a native migration.");
        }

        if (!boundaryOnRight)
        {
            throw new InvalidOperationException($"Partition function {function} of {partitionSet.Schema}.{partitionSet.ParentTable} must be RANGE RIGHT.");
        }

        var boundaries = new List<SqlServerPartitionBoundary>();

        await using (var boundaryCommand = new SqlCommand(BoundariesSql, connection, transaction))
        {
            boundaryCommand.Parameters.Add(new SqlParameter("@function", SqlDbType.NVarChar, 128) { Value = function });

            await using var reader = await boundaryCommand.ExecuteReaderAsync(cancellationToken);

            while (await reader.ReadAsync(cancellationToken))
            {
                boundaries.Add(new SqlServerPartitionBoundary(reader.GetInt32(0) + 1, DateTime.SpecifyKind(reader.GetDateTime(1), DateTimeKind.Utc)));
            }
        }

        return new SqlServerPartitioning(function, scheme, boundaries);
    }

    private const string PartitioningSql =
        "SELECT pf.name, ps.name, pf.boundary_value_on_right FROM sys.tables t " +
        "JOIN sys.schemas s ON s.schema_id = t.schema_id " +
        "JOIN sys.indexes i ON i.object_id = t.object_id AND i.index_id IN (0, 1) " +
        "JOIN sys.partition_schemes ps ON ps.data_space_id = i.data_space_id " +
        "JOIN sys.partition_functions pf ON pf.function_id = ps.function_id " +
        "WHERE s.name = @schema AND t.name = @table";

    private const string BoundariesSql =
        "SELECT prv.boundary_id, CAST(prv.value AS datetime2) FROM sys.partition_range_values prv " +
        "JOIN sys.partition_functions pf ON pf.function_id = prv.function_id " +
        "WHERE pf.name = @function ORDER BY prv.boundary_id";

    internal static IReadOnlyList<SqlServerPartitionBoundary> GetExpiredBoundaries(IReadOnlyList<SqlServerPartitionBoundary> boundaries, NativePartitionInterval interval, DateTime threshold)
    {
        return boundaries
            .Where(boundary => NpgsqlNativeDatabase.AddInterval(boundary.Value, interval) <= threshold)
            .OrderBy(boundary => boundary.Value)
            .ToList();
    }

    private static SqlCommand CreateCommand(NativeSqlStatement statement, SqlConnection connection, SqlTransaction? transaction)
    {
        var command = new SqlCommand(statement.Sql, connection, transaction);

        if (statement.CommandTimeoutSeconds.HasValue)
        {
            command.CommandTimeout = statement.CommandTimeoutSeconds.Value;
        }

        foreach (var parameter in statement.GetParameters())
        {
            command.Parameters.Add(CreateParameter(parameter));
        }

        return command;
    }

    internal static SqlParameter CreateParameter(NativeSqlParameter parameter)
    {
        var name = parameter.Name.StartsWith('@') ? parameter.Name : $"@{parameter.Name}";

        if (!parameter.Type.HasValue)
        {
            return new SqlParameter(name, ToSqlValue(parameter.Value, null));
        }

        var type = parameter.Type.Value;
        var sqlParameter = new SqlParameter(name, ToSqlDbType(type)) { Value = ToSqlValue(parameter.Value, type) };

        if (sqlParameter.SqlDbType == SqlDbType.NVarChar)
        {
            sqlParameter.Size = -1;
        }

        return sqlParameter;
    }

    internal static object ToSqlValue(object? value, NativeColumnType? type)
    {
        if (value is null)
        {
            return DBNull.Value;
        }

        if ((type.HasValue && IsArray(type.Value)) || (value is IEnumerable and not string and not byte[]))
        {
            return JsonSerializer.Serialize(value);
        }

        if (value is DateTime dateTime)
        {
            return ToUtc(dateTime);
        }

        if (value is DateTimeOffset dateTimeOffset)
        {
            return dateTimeOffset.UtcDateTime;
        }

        if (value is DateOnly dateOnly)
        {
            return dateOnly.ToDateTime(TimeOnly.MinValue);
        }

        return value;
    }

    private static DataTable BuildDataTable<TRow>(NativeBulkMerge<TRow> merge, IReadOnlyCollection<TRow> rows)
    {
        var table = new DataTable();

        foreach (var column in merge.Columns)
        {
            table.Columns.Add(column.Name, ToClrType(column.Type));
        }

        foreach (var row in rows)
        {
            var values = new object[merge.Columns.Count];

            for (var i = 0; i < merge.Columns.Count; i++)
            {
                var column = merge.Columns[i];

                values[i] = ToSqlValue(column.Value(row), column.Type);
            }

            table.Rows.Add(values);
        }

        return table;
    }

    internal static string BuildCreateStagingSql<TRow>(NativeBulkMerge<TRow> merge, string staging)
    {
        return $"SELECT TOP 0 {BuildColumnList(merge)} INTO {staging} FROM {Quote(merge.Schema)}.{Quote(merge.Table)}";
    }

    internal static string BuildMergeSql<TRow>(NativeBulkMerge<TRow> merge, string staging)
    {
        var on = string.Join(" AND ", merge.ConflictColumns.Select(column => $"target.{Quote(column)} = source.{Quote(column)}"));
        var columnList = BuildColumnList(merge);
        var sourceList = string.Join(", ", merge.Columns.Select(column => $"source.{Quote(column.Name)}"));
        var updates = merge.ConflictAction == NativeBulkConflictAction.DoUpdate
            ? merge.Columns
                .Where(column => !merge.ConflictColumns.Contains(column.Name, StringComparer.Ordinal))
                .Select(column => $"target.{Quote(column.Name)} = source.{Quote(column.Name)}")
                .ToList()
            : [];
        var matched = updates.Count == 0 ? string.Empty : $" WHEN MATCHED THEN UPDATE SET {string.Join(", ", updates)}";

        return $"MERGE INTO {Quote(merge.Schema)}.{Quote(merge.Table)} WITH (HOLDLOCK) AS target USING {staging} AS source ON {on}{matched} WHEN NOT MATCHED BY TARGET THEN INSERT ({columnList}) VALUES ({sourceList});";
    }

    internal static string BuildSplitRangeSql(string scheme, string function, DateTime boundary)
    {
        return $"ALTER PARTITION SCHEME {Quote(scheme)} NEXT USED [PRIMARY]; ALTER PARTITION FUNCTION {Quote(function)}() SPLIT RANGE ('{FormatTimestamp(boundary)}');";
    }

    internal static string BuildMergeRangeSql(string function, DateTime boundary)
    {
        return $"ALTER PARTITION FUNCTION {Quote(function)}() MERGE RANGE ('{FormatTimestamp(boundary)}');";
    }

    internal static string BuildTruncatePartitionsSql(NativeRangePartitionSet partitionSet, IEnumerable<int> partitionNumbers)
    {
        return $"TRUNCATE TABLE {Quote(partitionSet.Schema)}.{Quote(partitionSet.ParentTable)} WITH (PARTITIONS ({string.Join(", ", partitionNumbers.Select(number => number.ToString(CultureInfo.InvariantCulture)))}));";
    }

    private static string BuildColumnList<TRow>(NativeBulkMerge<TRow> merge)
    {
        return string.Join(", ", merge.Columns.Select(column => Quote(column.Name)));
    }

    private void LogIfSlow(string statementName, TimeSpan elapsed)
    {
        if (elapsed >= SlowCommandThreshold)
        {
            _logger.LogWarning("Native statement {Statement} on {Database} took {ElapsedMs} ms", statementName, Name, (long)elapsed.TotalMilliseconds);
        }
    }

    private static DateTime ToUtc(DateTime value) => value.Kind switch
    {
        DateTimeKind.Utc => value,
        DateTimeKind.Local => value.ToUniversalTime(),
        _ => DateTime.SpecifyKind(value, DateTimeKind.Utc)
    };

    private static string FormatTimestamp(DateTime value) => value.ToString("yyyy-MM-dd'T'HH:mm:ss", CultureInfo.InvariantCulture);

    internal static string Quote(string identifier) => $"[{identifier.Replace("]", "]]", StringComparison.Ordinal)}]";

    private static bool IsArray(NativeColumnType type) => type is
        NativeColumnType.Int16Array or
        NativeColumnType.Int32Array or
        NativeColumnType.Int64Array or
        NativeColumnType.DoubleArray or
        NativeColumnType.UuidArray or
        NativeColumnType.TextArray;

    internal static SqlDbType ToSqlDbType(NativeColumnType type) => type switch
    {
        NativeColumnType.Boolean => SqlDbType.Bit,
        NativeColumnType.Int16 => SqlDbType.SmallInt,
        NativeColumnType.Int32 => SqlDbType.Int,
        NativeColumnType.Int64 => SqlDbType.BigInt,
        NativeColumnType.Double => SqlDbType.Float,
        NativeColumnType.Numeric => SqlDbType.Decimal,
        NativeColumnType.Text => SqlDbType.NVarChar,
        NativeColumnType.Uuid => SqlDbType.UniqueIdentifier,
        NativeColumnType.TimestampTz => SqlDbType.DateTime2,
        NativeColumnType.Date => SqlDbType.Date,
        NativeColumnType.Int16Array or
        NativeColumnType.Int32Array or
        NativeColumnType.Int64Array or
        NativeColumnType.DoubleArray or
        NativeColumnType.UuidArray or
        NativeColumnType.TextArray => SqlDbType.NVarChar,
        _ => throw new ArgumentOutOfRangeException(nameof(type), type, null)
    };

    private static Type ToClrType(NativeColumnType type) => type switch
    {
        NativeColumnType.Boolean => typeof(bool),
        NativeColumnType.Int16 => typeof(short),
        NativeColumnType.Int32 => typeof(int),
        NativeColumnType.Int64 => typeof(long),
        NativeColumnType.Double => typeof(double),
        NativeColumnType.Numeric => typeof(decimal),
        NativeColumnType.Uuid => typeof(Guid),
        NativeColumnType.TimestampTz => typeof(DateTime),
        NativeColumnType.Date => typeof(DateTime),
        _ => typeof(string)
    };
}

internal sealed record SqlServerPartitionBoundary(int PartitionNumber, DateTime Value);

internal sealed record SqlServerPartitioning(string Function, string Scheme, IReadOnlyList<SqlServerPartitionBoundary> Boundaries);
using BiUM.Core.Database.Native;
using BiUM.Specialized.Database.Native;
using FluentAssertions;
using System.Data;
using Xunit;

namespace BiUM.Tests.Database.Native;

public sealed class SqlServerNativeDatabaseSqlTests
{
    private sealed record TestRow(int Id, DateTime At, double?[] Values);

    private sealed record TestMerge(NativeBulkConflictAction Action) : NativeBulkMerge<TestRow>
    {
        public override string Schema => "dbo";

        public override string Table => "SAMPLE";

        public override IReadOnlyList<NativeBulkColumn<TestRow>> Columns { get; } =
        [
            new("ID", NativeColumnType.Int32, row => row.Id),
            new("AT", NativeColumnType.TimestampTz, row => row.At),
            new("VALUES", NativeColumnType.DoubleArray, row => row.Values)
        ];

        public override IReadOnlyList<string> ConflictColumns { get; } = ["ID", "AT"];

        public override NativeBulkConflictAction ConflictAction => Action;
    }

    [Fact]
    public void BuildMergeSql_do_nothing_inserts_only_missing_rows()
    {
        var sql = SqlServerNativeDatabase.BuildMergeSql(new TestMerge(NativeBulkConflictAction.DoNothing), "#bulk_x");

        sql.Should().Be("MERGE INTO [dbo].[SAMPLE] WITH (HOLDLOCK) AS target USING #bulk_x AS source ON target.[ID] = source.[ID] AND target.[AT] = source.[AT] WHEN NOT MATCHED BY TARGET THEN INSERT ([ID], [AT], [VALUES]) VALUES (source.[ID], source.[AT], source.[VALUES]);");
    }

    [Fact]
    public void BuildMergeSql_do_update_sets_only_non_conflict_columns()
    {
        var sql = SqlServerNativeDatabase.BuildMergeSql(new TestMerge(NativeBulkConflictAction.DoUpdate), "#bulk_x");

        sql.Should().Contain("WHEN MATCHED THEN UPDATE SET target.[VALUES] = source.[VALUES] WHEN NOT MATCHED BY TARGET");
    }

    [Fact]
    public void BuildCreateStagingSql_copies_merge_columns_into_temp_table()
    {
        SqlServerNativeDatabase.BuildCreateStagingSql(new TestMerge(NativeBulkConflictAction.DoNothing), "#bulk_x")
            .Should().Be("SELECT TOP 0 [ID], [AT], [VALUES] INTO #bulk_x FROM [dbo].[SAMPLE]");
    }

    [Fact]
    public void Partition_sql_uses_partition_function_and_scheme()
    {
        var boundary = new DateTime(2026, 10, 15, 0, 0, 0, DateTimeKind.Utc);
        var set = new NativeRangePartitionSet("dbo", "READING", NativePartitionInterval.Day);

        SqlServerNativeDatabase.BuildSplitRangeSql("PS_READING", "PF_READING", boundary)
            .Should().Be("ALTER PARTITION SCHEME [PS_READING] NEXT USED [PRIMARY]; ALTER PARTITION FUNCTION [PF_READING]() SPLIT RANGE ('2026-10-15T00:00:00');");
        SqlServerNativeDatabase.BuildMergeRangeSql("PF_READING", boundary)
            .Should().Be("ALTER PARTITION FUNCTION [PF_READING]() MERGE RANGE ('2026-10-15T00:00:00');");
        SqlServerNativeDatabase.BuildTruncatePartitionsSql(set, [2, 3])
            .Should().Be("TRUNCATE TABLE [dbo].[READING] WITH (PARTITIONS (2, 3));");
    }

    [Fact]
    public void GetExpiredBoundaries_returns_partitions_ending_before_threshold()
    {
        var boundaries = new[]
        {
            new SqlServerPartitionBoundary(2, new DateTime(2026, 10, 1, 0, 0, 0, DateTimeKind.Utc)),
            new SqlServerPartitionBoundary(3, new DateTime(2026, 10, 2, 0, 0, 0, DateTimeKind.Utc)),
            new SqlServerPartitionBoundary(4, new DateTime(2026, 10, 3, 0, 0, 0, DateTimeKind.Utc))
        };

        var expired = SqlServerNativeDatabase.GetExpiredBoundaries(boundaries, NativePartitionInterval.Day, new DateTime(2026, 10, 3, 0, 0, 0, DateTimeKind.Utc));

        expired.Select(boundary => boundary.PartitionNumber).Should().Equal(2, 3);
    }

    [Fact]
    public void CreateParameter_prefixes_name_and_serializes_arrays_as_json()
    {
        var parameter = SqlServerNativeDatabase.CreateParameter(new NativeSqlParameter("ids", new[] { 1, 2 }, NativeColumnType.Int32Array));

        parameter.ParameterName.Should().Be("@ids");
        parameter.SqlDbType.Should().Be(SqlDbType.NVarChar);
        parameter.Value.Should().Be("[1,2]");
    }

    [Fact]
    public void CreateParameter_maps_null_and_utc_values()
    {
        SqlServerNativeDatabase.CreateParameter(new NativeSqlParameter("@x", null, NativeColumnType.Text)).Value.Should().Be(DBNull.Value);
        SqlServerNativeDatabase.CreateParameter(new NativeSqlParameter("at", new DateTimeOffset(2026, 1, 1, 3, 0, 0, TimeSpan.FromHours(3)), NativeColumnType.TimestampTz))
            .Value.Should().Be(new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc));
    }

    [Fact]
    public void ToSqlDbType_covers_every_native_type()
    {
        foreach (var type in Enum.GetValues<NativeColumnType>())
        {
            var act = () => SqlServerNativeDatabase.ToSqlDbType(type);

            act.Should().NotThrow();
        }
    }
}
using BiUM.Bolt.Database;
using BiUM.Bolt.Database.Entities;
using BiUM.Core.Common.Attributes;
using BiUM.Infrastructure.Common.Models;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using System.ComponentModel.DataAnnotations.Schema;
using Xunit;

namespace BiUM.Tests.Bolt;

public sealed class BoltBulkApplyTests
{
    [Fact]
    public void Build_ShouldOrderTablesByForeignKeysAndMergeIds()
    {
        using var context = CreateContext();
        var parentId = Guid.NewGuid();
        var childId = Guid.NewGuid();
        var translationId = Guid.NewGuid();
        var deletedTranslationId = Guid.NewGuid();

        var tables = BoltApplyPlan.Build(context,
        [
            Transaction(nameof(ApplyContext.Translations), false, translationId),
            Transaction(nameof(ApplyContext.Children), false, childId),
            Transaction(nameof(ApplyContext.Parents), false, parentId, parentId),
            Transaction(nameof(ApplyContext.Translations), true, deletedTranslationId),
            Transaction("Unknown", false, Guid.NewGuid())
        ], "public");

        tables.Select(t => t.Name).Should().Equal("APPLY_PARENT", "APPLY_CHILD", "APPLY_TRANSLATION");
        tables[0].Ids.Should().BeEquivalentTo([parentId]);
        tables[2].Ids.Should().BeEquivalentTo([translationId]);
        tables[2].DeleteIds.Should().BeEquivalentTo([deletedTranslationId]);
        tables[2].StageIds.Should().BeEquivalentTo([translationId, deletedTranslationId]);
    }

    [Fact]
    public void Build_ShouldMarkKeyLocalAndIgnoredColumns()
    {
        using var context = CreateContext();

        var parent = BoltApplyPlan.Build(context, [Transaction(nameof(ApplyContext.Parents), false, Guid.NewGuid())], "public").Single();

        parent.Schema.Should().Be("dbo");
        parent.KeyColumn.Should().Be("ID");
        parent.DeletedColumn.Should().Be("DELETED");
        parent.Columns.Single(c => c.Name == "ID").Compared.Should().BeFalse();
        parent.Columns.Single(c => c.Name == "SECRET").Should().Match<BoltApplyColumn>(c => c.Local && !c.Compared);
        parent.Columns.Single(c => c.Name == "CREATED").Should().Match<BoltApplyColumn>(c => !c.Local && !c.Compared);
        parent.Columns.Single(c => c.Name == "CODE").Compared.Should().BeTrue();
    }

    [Fact]
    public void Build_ShouldUseHardDeleteForNonBaseEntities()
    {
        using var context = CreateContext();

        var translation = BoltApplyPlan.Build(context, [Transaction(nameof(ApplyContext.Translations), true, Guid.NewGuid())], "public").Single();

        translation.DeletedColumn.Should().BeNull();
    }

    [Fact]
    public void Npgsql_ShouldBuildTempStageAndUpsertWithoutLocalColumns()
    {
        using var context = CreateContext();
        var parent = BoltApplyPlan.Build(context, [Transaction(nameof(ApplyContext.Parents), false, Guid.NewGuid())], "public").Single();

        NpgsqlBoltSql.CreateStage(parent, "bolt_x_0").Should().StartWith("CREATE TEMP TABLE \"bolt_x_0\" ON COMMIT DROP AS SELECT").And.EndWith("WITH NO DATA");
        NpgsqlBoltSql.DropStage("bolt_x_0").Should().Be("DROP TABLE IF EXISTS pg_temp.\"bolt_x_0\"");

        var upsert = NpgsqlBoltSql.Upsert(parent, "bolt_x_0");

        upsert.Should().Contain("ON CONFLICT (\"ID\") DO UPDATE SET");
        upsert.Should().Contain("\"CODE\" = EXCLUDED.\"CODE\"");
        upsert.Should().NotContain("\"SECRET\" = EXCLUDED");
        upsert.Should().Contain("IS DISTINCT FROM");
        upsert.Should().NotContain("t.\"CREATED\",");
    }

    [Fact]
    public void Npgsql_ShouldSoftOrHardDeleteRowsMissingInBolt()
    {
        using var context = CreateContext();
        var id = Guid.NewGuid();
        var tables = BoltApplyPlan.Build(context,
        [
            Transaction(nameof(ApplyContext.Parents), true, id),
            Transaction(nameof(ApplyContext.Translations), true, id)
        ], "public");

        NpgsqlBoltSql.DeleteMissing(tables.Single(t => t.Name == "APPLY_PARENT"), "s", [id])
            .Should().StartWith("UPDATE \"dbo\".\"APPLY_PARENT\" AS t SET \"DELETED\" = TRUE").And.Contain($"'{id:D}'").And.Contain("NOT EXISTS");
        NpgsqlBoltSql.DeleteMissing(tables.Single(t => t.Name == "APPLY_TRANSLATION"), "s", [id])
            .Should().StartWith("DELETE FROM \"dbo\".\"APPLY_TRANSLATION\" AS t").And.Contain("NOT EXISTS");
    }

    [Fact]
    public void SqlServer_ShouldBuildMergeWithoutLocalColumns()
    {
        using var context = CreateContext();
        var parent = BoltApplyPlan.Build(context, [Transaction(nameof(ApplyContext.Parents), false, Guid.NewGuid())], "dbo").Single();

        var merge = SqlServerBoltSql.Merge(parent, "bolt_x_0");

        merge.Should().StartWith("MERGE INTO [dbo].[APPLY_PARENT] AS t USING [#bolt_x_0] AS s");
        merge.Should().Contain("EXCEPT");
        merge.Should().Contain("t.[CODE] = s.[CODE]");
        merge.Should().NotContain("t.[SECRET] = s.[SECRET]");
        merge.Should().EndWith(";");
        SqlServerBoltSql.DropStage("bolt_x_0").Should().Be("IF OBJECT_ID(N'tempdb..#bolt_x_0') IS NOT NULL DROP TABLE [#bolt_x_0]");
    }

    [Fact]
    public void Compare_ShouldReportMissingAndChangedColumns()
    {
        using var context = CreateContext();
        var parent = BoltApplyPlan.Build(context, [Transaction(nameof(ApplyContext.Parents), false, Guid.NewGuid())], "public").Single();

        var bolt = new Dictionary<string, string>
        {
            ["dbo.APPLY_PARENT.ID"] = "uuid|NO|||",
            ["dbo.APPLY_PARENT.CODE"] = "text|NO|||",
            ["dbo.APPLY_PARENT.NEW_COLUMN"] = "text|YES|||"
        };
        var local = new Dictionary<string, string>
        {
            ["dbo.APPLY_PARENT.ID"] = "uuid|NO|||",
            ["dbo.APPLY_PARENT.CODE"] = "text|YES|||"
        };

        var differences = BoltSchemaCheck.Compare([parent], bolt, local);

        differences.Should().BeEquivalentTo("dbo.APPLY_PARENT.CODE: Bolt text|NO|||, local text|YES|||", "dbo.APPLY_PARENT.NEW_COLUMN: only in Bolt");
        BoltSchemaCheck.Compare([parent], bolt, bolt).Should().BeEmpty();
        BoltSchemaCheck.Compare([parent], new Dictionary<string, string>(), local).Should().Equal("dbo.APPLY_PARENT: table not found in Bolt");
    }

    [Fact]
    public async Task StageAsync_ShouldRecordStageBeforeFailureSoItCanBeDropped()
    {
        using var context = CreateContext();
        var tables = BoltApplyPlan.Build(context,
        [
            Transaction(nameof(ApplyContext.Parents), false, Guid.NewGuid()),
            Transaction(nameof(ApplyContext.Children), false, Guid.NewGuid())
        ], "public");
        var applier = new FakeApplier { FailOnStageOf = "APPLY_CHILD" };
        var stages = new List<string>();

        var act = () => BoltBulkApply.StageAsync(applier, tables, "run", stages, CancellationToken.None);

        await act.Should().ThrowAsync<InvalidOperationException>();
        stages.Should().Equal("bolt_run_0", "bolt_run_1");

        await BoltBulkApply.DropStagesAsync(applier, stages, NullLogger.Instance);

        applier.Dropped.Should().Equal("bolt_run_0", "bolt_run_1");
    }

    [Fact]
    public async Task DropStagesAsync_ShouldTryEveryStageWhenOneFails()
    {
        var applier = new FakeApplier { FailOnDropOf = "bolt_run_0" };

        await BoltBulkApply.DropStagesAsync(applier, ["bolt_run_0", "bolt_run_1"], NullLogger.Instance);

        applier.Dropped.Should().Equal("bolt_run_1");
    }

    [Fact]
    public async Task MergeAsync_ShouldDeleteChildrenFirstThenUpsertParentsFirst()
    {
        using var context = CreateContext();
        var tables = BoltApplyPlan.Build(context,
        [
            Transaction(nameof(ApplyContext.Children), true, Guid.NewGuid()),
            Transaction(nameof(ApplyContext.Parents), true, Guid.NewGuid())
        ], "public");
        var applier = new FakeApplier();
        var stages = await BoltBulkApply.StageAsync(applier, tables, "run", new List<string>(), CancellationToken.None);

        var affected = await BoltBulkApply.MergeAsync(applier, tables, stages, CancellationToken.None);

        applier.Calls.Should().Equal("delete:APPLY_CHILD", "delete:APPLY_PARENT", "upsert:APPLY_PARENT", "upsert:APPLY_CHILD");
        affected.Should().Be(4);
    }

    [Fact]
    public async Task StageAsync_ShouldCopyIdsInChunks()
    {
        using var context = CreateContext();
        var ids = Enumerable.Range(0, BoltBulkApply.IdChunkSize + 5).Select(_ => Guid.NewGuid()).ToArray();
        var tables = BoltApplyPlan.Build(context, [Transaction(nameof(ApplyContext.Parents), false, ids)], "public");
        var applier = new FakeApplier();

        _ = await BoltBulkApply.StageAsync(applier, tables, "run", new List<string>(), CancellationToken.None);

        applier.StagedChunkSizes.Should().Equal(BoltBulkApply.IdChunkSize, 5);
    }

    [Fact]
    public void Npgsql_ShouldBuildCopyCommandsForTheSameColumns()
    {
        using var context = CreateContext();
        var id = Guid.NewGuid();
        var parent = BoltApplyPlan.Build(context, [Transaction(nameof(ApplyContext.Parents), false, id)], "public").Single();

        var copyOut = NpgsqlBoltSql.CopyOut(parent, [id]);
        var copyIn = NpgsqlBoltSql.CopyIn(parent, "bolt_x_0");

        copyOut.Should().StartWith("COPY (SELECT ").And.Contain($"FROM \"dbo\".\"APPLY_PARENT\" WHERE \"ID\" IN ('{id:D}'))").And.EndWith("TO STDOUT (FORMAT BINARY)");
        copyIn.Should().StartWith("COPY \"bolt_x_0\" (").And.EndWith("FROM STDIN (FORMAT BINARY)");
        Between(copyOut, "COPY (SELECT ", " FROM").Should().Be(Between(copyIn, "COPY \"bolt_x_0\" (", ") FROM"));
    }

    [Fact]
    public void Upsert_ShouldOnlyInsertWhenNoColumnIsCompared()
    {
        using var context = CreateContext();
        var table = BoltApplyPlan.Build(context, [Transaction(nameof(ApplyContext.KeyOnly), false, Guid.NewGuid())], "public").Single();

        table.Columns.Should().NotContain(c => c.Compared);
        NpgsqlBoltSql.Upsert(table, "s").Should().EndWith("ON CONFLICT (\"ID\") DO NOTHING");
        SqlServerBoltSql.Merge(table, "s").Should().NotContain("WHEN MATCHED").And.Contain("WHEN NOT MATCHED BY TARGET THEN INSERT");
    }

    [Fact]
    public void Npgsql_ShouldCompareJsonColumnsAsText()
    {
        using var context = CreateContext();
        var table = BoltApplyPlan.Build(context, [Transaction(nameof(ApplyContext.Documents), false, Guid.NewGuid())], "public").Single();

        var upsert = NpgsqlBoltSql.Upsert(table, "s");

        upsert.Should().Contain("t.\"DATA\"::text").And.Contain("EXCLUDED.\"DATA\"::text");
        upsert.Should().Contain("\"DATA\" = EXCLUDED.\"DATA\"");
    }

    [Fact]
    public void SqlServer_ShouldBuildStageSourceDeleteAndXmlComparison()
    {
        using var context = new SqlServerApplyContext(new DbContextOptionsBuilder<SqlServerApplyContext>().UseSqlServer("Server=localhost;Database=unused").Options);
        var id = Guid.NewGuid();
        var tables = BoltApplyPlan.Build(context,
        [
            Transaction(nameof(SqlServerApplyContext.Documents), true, id),
            Transaction(nameof(SqlServerApplyContext.Translations), true, id)
        ], "dbo");
        var document = tables.Single(t => t.Name == "APPLY_XML");
        var translation = tables.Single(t => t.Name == "APPLY_TRANSLATION");

        SqlServerBoltSql.CreateStage(document, "bolt_x_0").Should().StartWith("SELECT TOP (0) ").And.EndWith("INTO [#bolt_x_0] FROM [dbo].[APPLY_XML]");
        SqlServerBoltSql.SelectSource(document, [id]).Should().EndWith($"FROM [dbo].[APPLY_XML] WHERE [ID] IN ('{id:D}')");
        SqlServerBoltSql.Merge(document, "bolt_x_0").Should().Contain("CAST(s.[DATA] AS nvarchar(max))").And.Contain("CAST(t.[DATA] AS nvarchar(max))");
        SqlServerBoltSql.DeleteMissing(document, "bolt_x_0", [id]).Should().StartWith("UPDATE t SET t.[DELETED] = 1 FROM [dbo].[APPLY_XML] AS t").And.Contain("NOT EXISTS (SELECT 1 FROM [#bolt_x_0] AS s");
        SqlServerBoltSql.DeleteMissing(translation, "bolt_x_0", [id]).Should().StartWith("DELETE t FROM [dbo].[APPLY_TRANSLATION] AS t");
    }

    [Fact]
    public void Order_ShouldStillIncludeTablesInForeignKeyCycles()
    {
        using var context = CreateContext();

        var tables = BoltApplyPlan.Build(context,
        [
            Transaction(nameof(ApplyContext.CycleB), false, Guid.NewGuid()),
            Transaction(nameof(ApplyContext.CycleA), false, Guid.NewGuid()),
            Transaction(nameof(ApplyContext.Parents), false, Guid.NewGuid())
        ], "public");

        tables.Select(t => t.Name).Should().Equal("APPLY_PARENT", "CYCLE_A", "CYCLE_B");
    }

    private static string Between(string text, string start, string end)
    {
        var from = text.IndexOf(start, StringComparison.Ordinal) + start.Length;

        return text[from..text.IndexOf(end, from, StringComparison.Ordinal)];
    }

    private static BoltTransaction Transaction(string table, bool delete, params Guid[] ids)
    {
        return new BoltTransaction
        {
            TableName = table,
            Ids = string.Join(";", ids),
            Delete = delete
        };
    }

    private static ApplyContext CreateContext()
    {
        return new ApplyContext(new DbContextOptionsBuilder<ApplyContext>().UseNpgsql("Host=localhost;Database=unused").Options);
    }

    private sealed class FakeApplier : IBoltBulkApplier
    {
        public string? FailOnStageOf { get; init; }

        public string? FailOnDropOf { get; init; }

        public List<string> Calls { get; } = [];

        public List<string> Dropped { get; } = [];

        public List<int> StagedChunkSizes { get; } = [];

        public Task CreateStageAsync(BoltApplyTable table, string stage, CancellationToken cancellationToken)
        {
            return Task.CompletedTask;
        }

        public Task StageAsync(BoltApplyTable table, string stage, IReadOnlyCollection<Guid> ids, CancellationToken cancellationToken)
        {
            if (table.Name == FailOnStageOf)
            {
                throw new InvalidOperationException("copy failed");
            }

            StagedChunkSizes.Add(ids.Count);

            return Task.CompletedTask;
        }

        public Task<int> DeleteMissingAsync(BoltApplyTable table, string stage, IReadOnlyCollection<Guid> ids, CancellationToken cancellationToken)
        {
            Calls.Add("delete:" + table.Name);

            return Task.FromResult(1);
        }

        public Task<int> UpsertAsync(BoltApplyTable table, string stage, CancellationToken cancellationToken)
        {
            Calls.Add("upsert:" + table.Name);

            return Task.FromResult(1);
        }

        public Task DropStageAsync(string stage, CancellationToken cancellationToken)
        {
            if (stage == FailOnDropOf)
            {
                throw new InvalidOperationException("drop failed");
            }

            Dropped.Add(stage);

            return Task.CompletedTask;
        }
    }

    [Table("APPLY_PARENT", Schema = "dbo")]
    public sealed class ApplyParent : BaseEntity
    {
        [Column("CODE")]
        public required string Code { get; set; }

        [BoltLocal]
        [Column("SECRET")]
        public string? Secret { get; set; }
    }

    [Table("APPLY_CHILD", Schema = "dbo")]
    public sealed class ApplyChild : BaseEntity
    {
        [Column("PARENT_REF_ID")]
        public Guid ParentRefId { get; set; }
    }

    [Table("APPLY_TRANSLATION", Schema = "dbo")]
    public sealed class ApplyTranslation : BaseAuditableEntity
    {
        [Column("ID")]
        public override Guid Id { get; set; }

        [Column("RECORD_ID")]
        public Guid RecordId { get; set; }
    }

    [Table("APPLY_KEY_ONLY", Schema = "dbo")]
    public sealed class ApplyKeyOnly : BaseAuditableEntity
    {
        [Column("ID")]
        public override Guid Id { get; set; }

        [Column("CORRELATION_ID")]
        public override Guid CorrelationId { get; set; }
    }

    [Table("APPLY_JSON", Schema = "dbo")]
    public sealed class ApplyJson : BaseEntity
    {
        [Column("DATA", TypeName = "json")]
        public string? Data { get; set; }
    }

    [Table("APPLY_XML", Schema = "dbo")]
    public sealed class ApplyXml : BaseEntity
    {
        [Column("DATA", TypeName = "xml")]
        public string? Data { get; set; }
    }

    [Table("CYCLE_A", Schema = "dbo")]
    public sealed class CycleA : BaseEntity
    {
        [Column("B_ID")]
        public Guid? BId { get; set; }
    }

    [Table("CYCLE_B", Schema = "dbo")]
    public sealed class CycleB : BaseEntity
    {
        [Column("A_ID")]
        public Guid? AId { get; set; }
    }

    public sealed class SqlServerApplyContext : DbContext
    {
        public SqlServerApplyContext(DbContextOptions<SqlServerApplyContext> options)
            : base(options)
        {
        }

        public DbSet<ApplyXml> Documents => Set<ApplyXml>();

        public DbSet<ApplyTranslation> Translations => Set<ApplyTranslation>();

        protected override void OnModelCreating(ModelBuilder modelBuilder)
        {
            _ = modelBuilder.Entity<ApplyTranslation>().HasOne<ApplyXml>().WithMany().HasForeignKey(x => x.RecordId);
        }
    }

    public sealed class ApplyContext : DbContext
    {
        public ApplyContext(DbContextOptions<ApplyContext> options)
            : base(options)
        {
        }

        public DbSet<ApplyParent> Parents => Set<ApplyParent>();

        public DbSet<ApplyChild> Children => Set<ApplyChild>();

        public DbSet<ApplyTranslation> Translations => Set<ApplyTranslation>();

        public DbSet<ApplyKeyOnly> KeyOnly => Set<ApplyKeyOnly>();

        public DbSet<ApplyJson> Documents => Set<ApplyJson>();

        public DbSet<CycleA> CycleA => Set<CycleA>();

        public DbSet<CycleB> CycleB => Set<CycleB>();

        protected override void OnModelCreating(ModelBuilder modelBuilder)
        {
            _ = modelBuilder.Entity<CycleA>().HasOne<CycleB>().WithMany().HasForeignKey(x => x.BId);
            _ = modelBuilder.Entity<CycleB>().HasOne<CycleA>().WithMany().HasForeignKey(x => x.AId);
            _ = modelBuilder.Entity<ApplyChild>().HasOne<ApplyParent>().WithMany().HasForeignKey(x => x.ParentRefId);
            _ = modelBuilder.Entity<ApplyTranslation>().HasOne<ApplyParent>().WithMany().HasForeignKey(x => x.RecordId);
        }
    }
}
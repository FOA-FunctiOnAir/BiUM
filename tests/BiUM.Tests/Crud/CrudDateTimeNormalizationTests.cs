using BiUM.Core.Constants;
using BiUM.Infrastructure.Common.Models;
using BiUM.Specialized.Services.Crud;
using FluentAssertions;
using System.Globalization;
using System.Reflection;
using System.Text.Json;
using Xunit;

namespace BiUM.Tests.Crud;

public sealed class CrudDateTimeNormalizationTests
{
    private static readonly MethodInfo NormalizeValueMethod = typeof(CrudService).GetMethod("NormalizeValue", BindingFlags.NonPublic | BindingFlags.Static)!;
    private static readonly MethodInfo ToPgSqlTypeMethod = typeof(CrudService).GetMethod("ToPgSqlType", BindingFlags.NonPublic | BindingFlags.Static)!;
    private static readonly MethodInfo GenerateDiffPgSqlMethod = typeof(CrudService).GetMethod("GenerateDiffPgSql", BindingFlags.NonPublic | BindingFlags.Static)!;

    private static readonly DateTime Utc = new(2026, 12, 20, 21, 30, 0, DateTimeKind.Utc);

    [Theory]
    [InlineData("2026-12-20T21:30:00Z")]
    [InlineData("2026-12-20T21:30:00.000Z")]
    [InlineData("2026-12-21T00:30:00+03:00")]
    [InlineData("2026-12-20T21:30:00")]
    public void NormalizeValue_ShouldParseDateTimeStringsAsUtcInvariantly(string raw)
    {
        var previous = CultureInfo.CurrentCulture;

        try
        {
            CultureInfo.CurrentCulture = new CultureInfo("tr-TR");

            var value = (DateTime)Normalize(Ids.DataType.DateTime, raw)!;

            value.Should().Be(Utc);
            value.Kind.Should().Be(DateTimeKind.Utc);

            var fromJson = (DateTime)Normalize(Ids.DataType.DateTime, JsonDocument.Parse($"\"{raw}\"").RootElement)!;

            fromJson.Should().Be(Utc);
        }
        finally
        {
            CultureInfo.CurrentCulture = previous;
        }
    }

    [Fact]
    public void NormalizeValue_ShouldConvertTypedDateTimesToUtc()
    {
        ((DateTime)Normalize(Ids.DataType.DateTime, DateTime.SpecifyKind(Utc, DateTimeKind.Unspecified))!).Kind.Should().Be(DateTimeKind.Utc);
        ((DateTime)Normalize(Ids.DataType.DateTime, new DateTimeOffset(2026, 12, 21, 0, 30, 0, TimeSpan.FromHours(3)))!).Should().Be(Utc);
    }

    [Fact]
    public void NormalizeValue_ShouldTakeDateOnlyFromInstantInUserTimeZone()
    {
        Normalize(Ids.DataType.DateOnly, "2026-12-21").Should().Be(new DateOnly(2026, 12, 21));
        Normalize(Ids.DataType.DateOnly, "2026-12-20T23:30:00Z").Should().Be(new DateOnly(2026, 12, 21));
    }

    [Fact]
    public void NormalizeValue_ShouldRejectInvalidDateTime()
    {
        var act = () => Normalize(Ids.DataType.DateTime, "21.12.2026 25:99");

        act.Should().Throw<TargetInvocationException>().WithInnerException<ArgumentException>();
    }

    [Fact]
    public void ToPgSqlType_ShouldCreateTimestamptzForDateTimeColumns()
    {
        ToPgSqlTypeMethod.Invoke(null, [new DomainCrudVersionColumn { PropertyName = "at", ColumnName = "AT", DataTypeId = Ids.DataType.DateTime }]).Should().Be("timestamp with time zone");
    }

    [Fact]
    public void GenerateDiffPgSql_ShouldConvertExistingTimestampColumnsToTimestamptz()
    {
        var crud = new DomainCrud { Name = "c", Code = "c", TableName = "MY_TABLE", ApplicationId = Guid.NewGuid(), TenantId = Guid.NewGuid() };
        var column = new DomainCrudVersionColumn { PropertyName = "at", ColumnName = "AT", DataTypeId = Ids.DataType.DateTime };
        var text = new DomainCrudVersionColumn { PropertyName = "name", ColumnName = "NAME", DataTypeId = Ids.DataType.String };

        var sql = (string)GenerateDiffPgSqlMethod.Invoke(null, [crud, new[] { column, text }, new[] { column, text }])!;

        sql.Should().Contain("data_type = 'timestamp without time zone'");
        sql.Should().Contain("ALTER COLUMN \"AT\" TYPE timestamp with time zone USING \"AT\" AT TIME ZONE 'UTC'");
        sql.Should().NotContain("ALTER COLUMN \"NAME\"");
    }

    private static object? Normalize(Guid dataTypeId, object? value)
    {
        return NormalizeValueMethod.Invoke(null, [dataTypeId, value]);
    }
}
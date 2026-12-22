using BiUM.Specialized.Services.DynamicExporter;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Spreadsheet;
using System.Globalization;
using Xunit;

namespace BiUM.Tests.DynamicExporter;

public sealed class DynamicExportExcelWriterTests
{
    [Fact]
    public void ExtractRowsFromApiResponse_ShouldConvertArrayValuesWithTypes()
    {
        const string json = """
            {
              "success": true,
              "value": [
                { "name": "A", "count": 3, "ratio": 1.5, "active": true, "closed": false, "note": null, "tags": ["x"], "child": { "id": 1 } },
                {},
                { "NAME": "B" }
              ],
              "totalCount": 2
            }
            """;

        var rows = DynamicExportExcelWriter.ExtractRowsFromApiResponse(json);

        Assert.Equal(2, rows.Count);

        var first = rows[0];

        Assert.Equal("A", first["name"]);
        Assert.Equal(3L, first["count"]);
        Assert.Equal(1.5d, first["ratio"]);
        Assert.Equal(true, first["active"]);
        Assert.Equal(false, first["closed"]);
        Assert.Null(first["note"]);
        Assert.Equal("[\"x\"]", first["tags"]);
        Assert.Equal("{ \"id\": 1 }", first["child"]);
        Assert.Equal("B", rows[1]["name"]);
    }

    [Fact]
    public void ExtractRowsFromApiResponse_ShouldWrapSingleObjectValue()
    {
        var rows = DynamicExportExcelWriter.ExtractRowsFromApiResponse("""{"value":{"id":7}}""");

        Assert.Single(rows);
        Assert.Equal(7L, rows[0]["id"]);
    }

    [Theory]
    [InlineData("""{"value":{}}""")]
    [InlineData("""{"value":null}""")]
    [InlineData("""{"value":"text"}""")]
    [InlineData("""{"success":true}""")]
    [InlineData("""{"value":[]}""")]
    public void ExtractRowsFromApiResponse_ShouldReturnEmptyForMissingOrEmptyValues(string json)
    {
        Assert.Empty(DynamicExportExcelWriter.ExtractRowsFromApiResponse(json));
    }

    [Fact]
    public void WriteRows_ShouldCreateWorkbookWithOnlyExportSheetForNoRows()
    {
        var bytes = DynamicExportExcelWriter.WriteRows([]);

        var (sheetNames, rows) = Read(bytes);

        Assert.Equal(["Export"], sheetNames);
        Assert.Empty(rows);
    }

    [Fact]
    public void WriteRows_ShouldWriteHeaderFromAllColumnsAndFormatValuesInvariantly()
    {
        var previous = CultureInfo.CurrentCulture;

        try
        {
            CultureInfo.CurrentCulture = new CultureInfo("tr-TR");

            IReadOnlyList<IDictionary<string, object?>> input =
            [
                new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase) { ["Name"] = "A", ["Amount"] = 1.5m },
                new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase) { ["name"] = "B", ["Note"] = null, ["Date"] = new DateTime(2026, 12, 11, 8, 30, 0) }
            ];

            var (_, rows) = Read(DynamicExportExcelWriter.WriteRows(input));

            Assert.Equal(3, rows.Count);
            Assert.Equal(["Name", "Amount", "Note", "Date"], rows[0].Select(c => c.Text));
            Assert.Equal(["A1", "B1", "C1", "D1"], rows[0].Select(c => c.Reference));
            Assert.Equal(["A3", "B3", "C3", "D3"], rows[2].Select(c => c.Reference));
            Assert.Equal(["A", "1.5", string.Empty, string.Empty], rows[1].Select(c => c.Text));
            Assert.Equal(["B", string.Empty, string.Empty, new DateTime(2026, 12, 11, 8, 30, 0).ToOADate().ToString(CultureInfo.InvariantCulture)], rows[2].Select(c => c.Text));
        }
        finally
        {
            CultureInfo.CurrentCulture = previous;
        }
    }

    [Fact]
    public void WriteRows_ShouldWriteIsoDatesAsDateCellsInUserTimeZone()
    {
        var istanbul = TimeZoneInfo.FindSystemTimeZoneById("Europe/Istanbul");

        IReadOnlyList<IDictionary<string, object?>> input =
        [
            new Dictionary<string, object?>
            {
                ["instant"] = "2026-12-20T21:30:00Z",
                ["offset"] = "2026-12-21T00:30:00+03:00",
                ["bare"] = "2026-12-20T21:30:00",
                ["day"] = "2026-12-21",
                ["code"] = "2026-12-21-A",
                ["number"] = 5L
            }
        ];

        var bytes = DynamicExportExcelWriter.WriteRows(input, istanbul);
        var (_, rows) = Read(bytes);
        var styles = ReadStyleIndexes(bytes);
        var expectedInstant = new DateTime(2026, 12, 21, 0, 30, 0).ToOADate().ToString(CultureInfo.InvariantCulture);
        var expectedDay = new DateTime(2026, 12, 21).ToOADate().ToString(CultureInfo.InvariantCulture);

        Assert.Equal([expectedInstant, expectedInstant, expectedInstant, expectedDay, "2026-12-21-A", "5"], rows[1].Select(c => c.Text));
        Assert.Equal([2u, 2u, 2u, 1u, 0u, 0u], styles);
        Assert.Equal([0u, 14u, 22u], ReadNumberFormatIds(bytes));
    }

    [Fact]
    public void WriteRows_ShouldWriteUtcWhenNoTimeZoneGiven()
    {
        var (_, rows) = Read(DynamicExportExcelWriter.WriteRows([new Dictionary<string, object?> { ["at"] = "2026-12-20T21:30:00Z" }]));

        Assert.Equal(new DateTime(2026, 12, 20, 21, 30, 0).ToOADate().ToString(CultureInfo.InvariantCulture), rows[1][0].Text);
    }

    [Fact]
    public void WriteRows_ShouldUseMultiLetterColumnNamesAfterZ()
    {
        var row = Enumerable.Range(1, 28).ToDictionary(i => $"c{i}", i => (object?)i);

        var (_, rows) = Read(DynamicExportExcelWriter.WriteRows([row]));

        Assert.Equal("Z1", rows[0][25].Reference);
        Assert.Equal("AA1", rows[0][26].Reference);
        Assert.Equal("AB2", rows[1][27].Reference);
        Assert.Equal("28", rows[1][27].Text);
    }

    private static List<uint> ReadStyleIndexes(byte[] bytes)
    {
        using var stream = new MemoryStream(bytes);
        using var document = SpreadsheetDocument.Open(stream, false);

        return document.WorkbookPart!.WorksheetParts.Single().Worksheet.GetFirstChild<SheetData>()!.Elements<Row>()
            .Skip(1)
            .First()
            .Elements<Cell>()
            .Select(c => c.StyleIndex?.Value ?? 0u)
            .ToList();
    }

    private static List<uint> ReadNumberFormatIds(byte[] bytes)
    {
        using var stream = new MemoryStream(bytes);
        using var document = SpreadsheetDocument.Open(stream, false);

        return document.WorkbookPart!.WorkbookStylesPart!.Stylesheet.CellFormats!.Elements<CellFormat>()
            .Select(f => f.NumberFormatId?.Value ?? 0u)
            .ToList();
    }

    private static (List<string> SheetNames, List<List<(string Reference, string Text)>> Rows) Read(byte[] bytes)
    {
        using var stream = new MemoryStream(bytes);
        using var document = SpreadsheetDocument.Open(stream, false);

        var workbookPart = document.WorkbookPart!;
        var sheetNames = workbookPart.Workbook.Sheets!.Elements<Sheet>().Select(s => s.Name!.Value!).ToList();
        var worksheetPart = workbookPart.WorksheetParts.Single();
        var rows = worksheetPart.Worksheet.GetFirstChild<SheetData>()!.Elements<Row>()
            .Select(r => r.Elements<Cell>().Select(c => (c.CellReference!.Value!, c.CellValue?.Text ?? string.Empty)).ToList())
            .ToList();

        return (sheetNames, rows);
    }
}
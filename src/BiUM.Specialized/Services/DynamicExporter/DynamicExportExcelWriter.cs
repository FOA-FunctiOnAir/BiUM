using BiUM.Core.Common.Utils;
using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Spreadsheet;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace BiUM.Specialized.Services.DynamicExporter;

public static partial class DynamicExportExcelWriter
{
    private const uint DateStyleIndex = 1;
    private const uint DateTimeStyleIndex = 2;
    private const uint ExcelShortDateFormatId = 14;
    private const uint ExcelDateTimeFormatId = 22;

    public static byte[] WriteRows(IReadOnlyList<IDictionary<string, object?>> rows, TimeZoneInfo? timeZone = null)
    {
        using var stream = new MemoryStream();
        using (var document = SpreadsheetDocument.Create(stream, SpreadsheetDocumentType.Workbook))
        {
            var workbookPart = document.AddWorkbookPart();
            workbookPart.Workbook = new Workbook();
            var stylesPart = workbookPart.AddNewPart<WorkbookStylesPart>();
            stylesPart.Stylesheet = CreateStylesheet();
            var worksheetPart = workbookPart.AddNewPart<WorksheetPart>();
            var sheetData = new SheetData();
            worksheetPart.Worksheet = new Worksheet(sheetData);
            var sheets = workbookPart.Workbook.AppendChild(new Sheets());
            sheets.Append(new Sheet
            {
                Id = workbookPart.GetIdOfPart(worksheetPart),
                SheetId = 1,
                Name = "Export"
            });

            if (rows.Count == 0)
            {
                document.Save();

                return stream.ToArray();
            }

            var columns = rows.SelectMany(r => r.Keys).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            uint rowIndex = 1;
            var headerRow = new Row { RowIndex = rowIndex };
            uint colIndex = 1;

            foreach (var column in columns)
            {
                headerRow.Append(CreateTextCell(GetColumnName(colIndex++) + rowIndex, column));
            }

            sheetData.Append(headerRow);

            foreach (var row in rows)
            {
                rowIndex++;
                var dataRow = new Row { RowIndex = rowIndex };
                colIndex = 1;

                foreach (var column in columns)
                {
                    row.TryGetValue(column, out var value);
                    dataRow.Append(CreateValueCell(GetColumnName(colIndex++) + rowIndex, value, timeZone));
                }

                sheetData.Append(dataRow);
            }

            document.Save();
        }

        return stream.ToArray();
    }

    public static List<IDictionary<string, object?>> ExtractRowsFromApiResponse(string json)
    {
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;

        if (root.TryGetProperty("value", out var valueElement))
        {
            if (valueElement.ValueKind == JsonValueKind.Array)
            {
                return valueElement.EnumerateArray()
                    .Select(e => (IDictionary<string, object?>)ToDictionary(e))
                    .Where(x => x.Count > 0)
                    .ToList();
            }

            if (valueElement.ValueKind == JsonValueKind.Object)
            {
                var single = ToDictionary(valueElement);

                return single.Count > 0 ? new List<IDictionary<string, object?>> { single } : [];
            }
        }

        return [];
    }

    private static Dictionary<string, object?> ToDictionary(JsonElement element)
    {
        var dict = new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase);

        if (element.ValueKind != JsonValueKind.Object)
        {
            return dict;
        }

        foreach (var property in element.EnumerateObject())
        {
            dict[property.Name] = property.Value.ValueKind switch
            {
                JsonValueKind.String => property.Value.GetString(),
                JsonValueKind.Number when property.Value.TryGetInt64(out var l) => l,
                JsonValueKind.Number => property.Value.GetDouble(),
                JsonValueKind.True => true,
                JsonValueKind.False => false,
                JsonValueKind.Null => null,
                _ => property.Value.GetRawText()
            };
        }

        return dict;
    }

    private static Cell CreateValueCell(string cellReference, object? value, TimeZoneInfo? timeZone)
    {
        switch (value)
        {
            case DateTime dateTime:
                return CreateDateCell(cellReference, UserTimeZone.ToUserTime(dateTime, timeZone), DateTimeStyleIndex);
            case DateTimeOffset dateTimeOffset:
                return CreateDateCell(cellReference, UserTimeZone.ToUserTime(dateTimeOffset, timeZone), DateTimeStyleIndex);
            case DateOnly dateOnly:
                return CreateDateCell(cellReference, dateOnly.ToDateTime(TimeOnly.MinValue), DateStyleIndex);
        }

        if (value is string text)
        {
            if (DateOnlyPattern().IsMatch(text) && DateOnly.TryParseExact(text, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date))
            {
                return CreateDateCell(cellReference, date.ToDateTime(TimeOnly.MinValue), DateStyleIndex);
            }

            if (DateTimePattern().IsMatch(text) && DateTimeOffset.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var instant))
            {
                return CreateDateCell(cellReference, UserTimeZone.ToUserTime(instant.UtcDateTime, timeZone), DateTimeStyleIndex);
            }
        }

        return CreateTextCell(cellReference, FormatCellValue(value));
    }

    private static Cell CreateDateCell(string cellReference, DateTime value, uint styleIndex)
    {
        return new Cell
        {
            CellReference = cellReference,
            StyleIndex = styleIndex,
            CellValue = new CellValue(value.ToOADate().ToString(CultureInfo.InvariantCulture))
        };
    }

    private static Stylesheet CreateStylesheet()
    {
        return new Stylesheet(
            new Fonts(new Font()) { Count = 1 },
            new Fills(new Fill(new PatternFill { PatternType = PatternValues.None }), new Fill(new PatternFill { PatternType = PatternValues.Gray125 })) { Count = 2 },
            new Borders(new Border()) { Count = 1 },
            new CellStyleFormats(new CellFormat()) { Count = 1 },
            new CellFormats(
                new CellFormat(),
                new CellFormat { NumberFormatId = ExcelShortDateFormatId, ApplyNumberFormat = true },
                new CellFormat { NumberFormatId = ExcelDateTimeFormatId, ApplyNumberFormat = true })
            { Count = 3 });
    }

    [GeneratedRegex(@"^\d{4}-\d{2}-\d{2}$")]
    private static partial Regex DateOnlyPattern();

    [GeneratedRegex(@"^\d{4}-\d{2}-\d{2}T\d{2}:\d{2}(:\d{2}(\.\d{1,7})?)?(Z|[+-]\d{2}:\d{2})?$")]
    private static partial Regex DateTimePattern();

    private static Cell CreateTextCell(string cellReference, string? text)
    {
        return new Cell
        {
            CellReference = cellReference,
            DataType = CellValues.String,
            CellValue = new CellValue(text ?? string.Empty)
        };
    }

    private static string FormatCellValue(object? value)
    {
        return value switch
        {
            null => string.Empty,
            IFormattable formattable => formattable.ToString(null, System.Globalization.CultureInfo.InvariantCulture) ?? string.Empty,
            _ => value.ToString() ?? string.Empty
        };
    }

    private static string GetColumnName(uint index)
    {
        var dividend = index;
        var columnName = string.Empty;

        while (dividend > 0)
        {
            var modulo = (dividend - 1) % 26;
            columnName = Convert.ToChar(65 + modulo) + columnName;
            dividend = (dividend - modulo) / 26;
        }

        return columnName;
    }
}
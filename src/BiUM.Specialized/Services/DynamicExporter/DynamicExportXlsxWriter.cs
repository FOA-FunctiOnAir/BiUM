using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Spreadsheet;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;

namespace BiUM.Specialized.Services.DynamicExporter;

public sealed class DynamicExportXlsxWriter : IDynamicExportWriter
{
    private const uint DateStyle = 1;
    private const uint DateTimeStyle = 2;
    private const uint HeaderStyle = 3;
    private const uint TitleStyle = 4;
    private const uint IntegerStyle = 5;
    private const uint DecimalStyle = 6;
    private const uint NoteStyle = 7;
    private const int MaxCellLength = 32_767;
    private const int WidthSampleRows = 200;

    public string Format => DynamicExportFormats.Xlsx;

    public string MimeType => "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet";

    public byte[] Write(DynamicExportDocument document, TimeZoneInfo timeZone)
    {
        var culture = DynamicExportValues.Culture(document);
        var rows = document.IsSingleTable ? TableRows(document.Blocks[0].Table!, false, culture, timeZone) : DocumentRows(document, culture, timeZone);
        var widths = document.IsSingleTable ? Widths(document.Blocks[0].Table!, culture, timeZone) : [80d];

        using var stream = new MemoryStream();

        using (var spreadsheet = SpreadsheetDocument.Create(stream, SpreadsheetDocumentType.Workbook))
        {
            var workbookPart = spreadsheet.AddWorkbookPart();

            workbookPart.Workbook = new Workbook();

            var stylesPart = workbookPart.AddNewPart<WorkbookStylesPart>();

            stylesPart.Stylesheet = CreateStylesheet();

            var worksheetPart = workbookPart.AddNewPart<WorksheetPart>();

            using (var writer = OpenXmlWriter.Create(worksheetPart))
            {
                writer.WriteStartElement(new Worksheet());

                if (document.IsSingleTable)
                {
                    writer.WriteStartElement(new SheetViews());
                    writer.WriteStartElement(new SheetView { WorkbookViewId = 0 });
                    writer.WriteElement(new Pane { VerticalSplit = 1, TopLeftCell = "A2", ActivePane = PaneValues.BottomLeft, State = PaneStateValues.Frozen });
                    writer.WriteEndElement();
                    writer.WriteEndElement();
                }

                if (widths.Count > 0)
                {
                    writer.WriteStartElement(new Columns());

                    for (var index = 0; index < widths.Count; index++)
                    {
                        writer.WriteElement(new Column { Min = (uint)index + 1, Max = (uint)index + 1, Width = widths[index], CustomWidth = true });
                    }

                    writer.WriteEndElement();
                }

                writer.WriteStartElement(new SheetData());

                foreach (var cells in rows)
                {
                    writer.WriteStartElement(new Row());

                    foreach (var cell in cells)
                    {
                        writer.WriteElement(cell);
                    }

                    writer.WriteEndElement();
                }

                writer.WriteEndElement();
                writer.WriteEndElement();
            }

            workbookPart.Workbook.AppendChild(new Sheets()).Append(new Sheet
            {
                Id = workbookPart.GetIdOfPart(worksheetPart),
                SheetId = 1,
                Name = SheetName(document.Title)
            });

            workbookPart.Workbook.Save();
        }

        return stream.ToArray();
    }

    private static IEnumerable<IReadOnlyList<Cell>> DocumentRows(DynamicExportDocument document, CultureInfo culture, TimeZoneInfo timeZone)
    {
        yield return [Text(document.Title, TitleStyle)];
        yield return [];

        foreach (var block in document.Blocks)
        {
            switch (block.Kind)
            {
                case DynamicExportBlockKind.Heading:
                    yield return [Text(block.Text, block.Level == 1 ? TitleStyle : HeaderStyle)];

                    break;
                case DynamicExportBlockKind.Paragraph:
                    yield return [Text(block.Text, 0)];

                    break;
                case DynamicExportBlockKind.Note:
                    yield return [Text(block.Text, NoteStyle)];

                    break;
                case DynamicExportBlockKind.Metrics:
                    foreach (var metric in block.Metrics)
                    {
                        yield return [Text(metric.Label, HeaderStyle), Text(metric.Value, 0)];
                    }

                    break;
                case DynamicExportBlockKind.Table when block.Table is { } table:
                    foreach (var row in TableRows(table, true, culture, timeZone))
                    {
                        yield return row;
                    }

                    break;
                case DynamicExportBlockKind.Chart when block.Chart is { } chart:
                    foreach (var row in TableRows(ChartTable(chart), true, culture, timeZone))
                    {
                        yield return row;
                    }

                    break;
            }

            yield return [];
        }
    }

    private static IEnumerable<IReadOnlyList<Cell>> TableRows(DynamicExportTable table, bool withTitle, CultureInfo culture, TimeZoneInfo timeZone)
    {
        if (withTitle && !string.IsNullOrWhiteSpace(table.Title))
        {
            yield return [Text(table.Title, HeaderStyle)];
        }

        yield return table.Columns.Select(column => Text(column.Label, HeaderStyle)).ToList();

        foreach (var row in table.Rows)
        {
            yield return table.Columns.Select((column, index) => Value(index < row.Count ? row[index] : null, column.Kind, culture, timeZone)).ToList();
        }
    }

    public static DynamicExportTable ChartTable(DynamicExportChart chart) => new()
    {
        Title = chart.Title,
        Columns = chart.Series
            .Select(series => new DynamicExportColumn { Label = series.Name, Kind = DynamicExportValueKind.Decimal })
            .Prepend(new DynamicExportColumn { Label = string.Empty })
            .ToList(),
        Rows = chart.Labels
            .Select((label, index) => (IReadOnlyList<object?>)chart.Series.Select(series => index < series.Values.Count ? (object?)series.Values[index] : null).Prepend(label).ToList())
            .ToList()
    };

    private static List<double> Widths(DynamicExportTable table, CultureInfo culture, TimeZoneInfo timeZone)
    {
        return table.Columns
            .Select((column, index) => table.Rows
                .Take(WidthSampleRows)
                .Select(row => index < row.Count ? DynamicExportValues.Text(row[index], column.Kind, culture, timeZone).Length : 0)
                .Append(column.Label.Length)
                .Max())
            .Select(length => (double)Math.Clamp(length + 2, 10, 60))
            .ToList();
    }

    private static Cell Value(object? value, DynamicExportValueKind kind, CultureInfo culture, TimeZoneInfo timeZone)
    {
        switch (value)
        {
            case null:
                return new Cell();
            case DateOnly date:
                return Date(date.ToDateTime(TimeOnly.MinValue), DateStyle);
            case DateTimeOffset instant:
                return Value(instant.UtcDateTime, kind, culture, timeZone);
            case DateTime time:
                var local = DynamicExportValues.ToLocal(time, timeZone);

                return Date(local, kind == DynamicExportValueKind.Date || (kind != DynamicExportValueKind.DateTime && local.TimeOfDay == TimeSpan.Zero) ? DateStyle : DateTimeStyle);
            case string text:
                return Text(text, 0);
            case bool:
                return Text(DynamicExportValues.Text(value, kind, culture, timeZone), 0);
        }

        if (DynamicExportValues.TryNumber(value, out var number))
        {
            return new Cell
            {
                DataType = CellValues.Number,
                StyleIndex = kind == DynamicExportValueKind.Integer || number == decimal.Truncate(number) ? IntegerStyle : DecimalStyle,
                CellValue = new CellValue(number.ToString(CultureInfo.InvariantCulture))
            };
        }

        return Text(DynamicExportValues.Text(value, kind, culture, timeZone), 0);
    }

    private static Cell Date(DateTime value, uint style) => new()
    {
        StyleIndex = style,
        CellValue = new CellValue(value.ToOADate().ToString(CultureInfo.InvariantCulture))
    };

    private static Cell Text(string? text, uint style)
    {
        var value = text ?? string.Empty;

        return new Cell
        {
            DataType = CellValues.InlineString,
            StyleIndex = style,
            InlineString = new InlineString(new Text(value.Length > MaxCellLength ? value[..MaxCellLength] : value) { Space = SpaceProcessingModeValues.Preserve })
        };
    }

    public static string SheetName(string? title)
    {
        var invalid = new[] { '[', ']', ':', '*', '?', '/', '\\' };
        var name = new string((title ?? string.Empty).Select(character => invalid.Contains(character) ? ' ' : character).ToArray()).Trim().Trim('\'');

        if (name.Length == 0)
        {
            return "Export";
        }

        return name.Length > 31 ? name[..31].TrimEnd() : name;
    }

    private static Stylesheet CreateStylesheet()
    {
        return new Stylesheet(
            new Fonts(
                new Font(),
                new Font(new Bold()),
                new Font(new Bold(), new FontSize { Val = 14 }),
                new Font(new Italic(), new Color { Rgb = "FF666666" }))
            { Count = 4 },
            new Fills(
                new Fill(new PatternFill { PatternType = PatternValues.None }),
                new Fill(new PatternFill { PatternType = PatternValues.Gray125 }),
                new Fill(new PatternFill(new ForegroundColor { Rgb = "FFE8EEF5" }) { PatternType = PatternValues.Solid }))
            { Count = 3 },
            new Borders(new Border()) { Count = 1 },
            new CellStyleFormats(new CellFormat()) { Count = 1 },
            new CellFormats(
                new CellFormat(),
                new CellFormat { NumberFormatId = 14, ApplyNumberFormat = true },
                new CellFormat { NumberFormatId = 22, ApplyNumberFormat = true },
                new CellFormat { FontId = 1, FillId = 2, ApplyFont = true, ApplyFill = true },
                new CellFormat { FontId = 2, ApplyFont = true },
                new CellFormat { NumberFormatId = 3, ApplyNumberFormat = true },
                new CellFormat { NumberFormatId = 4, ApplyNumberFormat = true },
                new CellFormat { FontId = 3, ApplyFont = true })
            { Count = 8 });
    }
}
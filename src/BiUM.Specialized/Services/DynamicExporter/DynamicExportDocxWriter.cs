using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Wordprocessing;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;

namespace BiUM.Specialized.Services.DynamicExporter;

public sealed class DynamicExportDocxWriter : IDynamicExportWriter
{
    private const string Font = "Calibri";
    private const string AccentColor = "1F3A5F";
    private const string HeaderFill = "E8EEF5";
    private const string BorderColor = "C9D3DF";
    private const int BarLength = 30;

    public string Format => DynamicExportFormats.Docx;

    public string MimeType => "application/vnd.openxmlformats-officedocument.wordprocessingml.document";

    public byte[] Write(DynamicExportDocument document, TimeZoneInfo timeZone)
    {
        var culture = DynamicExportValues.Culture(document);

        using var stream = new MemoryStream();

        using (var word = WordprocessingDocument.Create(stream, WordprocessingDocumentType.Document))
        {
            var mainPart = word.AddMainDocumentPart();
            var body = new Body();

            mainPart.Document = new Document(body);
            body.Append(Paragraph(document.Title, 32, true, AccentColor, false, 240));

            foreach (var block in document.Blocks)
            {
                switch (block.Kind)
                {
                    case DynamicExportBlockKind.Heading:
                        body.Append(Paragraph(block.Text, block.Level == 1 ? 26 : 23, true, AccentColor, false, 120, 240));

                        break;
                    case DynamicExportBlockKind.Paragraph:
                        foreach (var text in (block.Text ?? string.Empty).Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                        {
                            body.Append(Paragraph(text, 21, false, null, false, 120));
                        }

                        break;
                    case DynamicExportBlockKind.Note:
                        body.Append(Paragraph(block.Text, 17, false, "666666", true, 120));

                        break;
                    case DynamicExportBlockKind.Metrics:
                        body.Append(Table(
                            null,
                            block.Metrics.Select(metric => (IReadOnlyList<(string Text, bool Number)>)[(metric.Label, false), (metric.Value, true)]).ToList(),
                            false));
                        body.Append(Spacer());

                        break;
                    case DynamicExportBlockKind.Table when block.Table is { } table:
                        AppendCaption(body, table.Title);
                        body.Append(Table(
                            table.Columns.Select(column => column.Label).ToList(),
                            table.Rows.Select(row => (IReadOnlyList<(string Text, bool Number)>)table.Columns.Select((column, index) => Cell(index < row.Count ? row[index] : null, column.Kind, culture, timeZone)).ToList()).ToList(),
                            table.Columns.Count > 6));
                        body.Append(Spacer());

                        break;
                    case DynamicExportBlockKind.Chart when block.Chart is { Labels.Count: > 0 } chart:
                        AppendCaption(body, chart.Title);
                        body.Append(ChartTable(chart, culture));
                        body.Append(Spacer());

                        break;
                }
            }

            body.Append(new SectionProperties(
                new PageSize { Width = 11906, Height = 16838 },
                new PageMargin { Top = 1134, Bottom = 1134, Left = 1134, Right = 1134, Header = 708, Footer = 708, Gutter = 0 }));
            mainPart.Document.Save();
        }

        return stream.ToArray();
    }

    private static (string Text, bool Number) Cell(object? value, DynamicExportValueKind kind, CultureInfo culture, TimeZoneInfo timeZone)
    {
        var number = value is not string && value is not bool && DynamicExportValues.TryNumber(value, out _);

        return (DynamicExportValues.Text(value, kind, culture, timeZone), number);
    }

    private static void AppendCaption(Body body, string? title)
    {
        if (string.IsNullOrWhiteSpace(title))
        {
            return;
        }

        body.Append(Paragraph(title, 21, true, null, false, 60));
    }

    private static Table ChartTable(DynamicExportChart chart, CultureInfo culture)
    {
        var first = chart.Series.FirstOrDefault();
        var maximum = first?.Values.Select(Math.Abs).DefaultIfEmpty(0).Max() ?? 0;
        var header = chart.Series.Select(series => series.Name).Prepend(string.Empty).Append(string.Empty).ToList();
        var rows = chart.Labels
            .Select((label, index) =>
            {
                var cells = chart.Series
                    .Select(series => (index < series.Values.Count ? series.Values[index].ToString("#,##0.##", culture) : string.Empty, true))
                    .Prepend((label, false))
                    .ToList();
                var value = first is not null && index < first.Values.Count ? Math.Abs(first.Values[index]) : 0;
                var length = maximum == 0 ? 0 : (int)Math.Round(value / maximum * BarLength, MidpointRounding.AwayFromZero);

                cells.Add((new string('█', length), false));

                return (IReadOnlyList<(string Text, bool Number)>)cells;
            })
            .ToList();

        return Table(header, rows, false);
    }

    private static Table Table(IReadOnlyList<string>? header, IReadOnlyList<IReadOnlyList<(string Text, bool Number)>> rows, bool small)
    {
        var size = small ? 15 : 18;
        var table = new Table(new TableProperties(
            new TableWidth { Width = "5000", Type = TableWidthUnitValues.Pct },
            new TableBorders(
                new TopBorder { Val = BorderValues.Single, Size = 4, Color = BorderColor },
                new LeftBorder { Val = BorderValues.Single, Size = 4, Color = BorderColor },
                new BottomBorder { Val = BorderValues.Single, Size = 4, Color = BorderColor },
                new RightBorder { Val = BorderValues.Single, Size = 4, Color = BorderColor },
                new InsideHorizontalBorder { Val = BorderValues.Single, Size = 4, Color = BorderColor },
                new InsideVerticalBorder { Val = BorderValues.Single, Size = 4, Color = BorderColor }),
            new TableCellMarginDefault(
                new TopMargin { Width = "40", Type = TableWidthUnitValues.Dxa },
                new TableCellLeftMargin { Width = 80, Type = TableWidthValues.Dxa },
                new BottomMargin { Width = "40", Type = TableWidthUnitValues.Dxa },
                new TableCellRightMargin { Width = 80, Type = TableWidthValues.Dxa })));

        if (header is not null)
        {
            var row = new TableRow(new TableRowProperties(new TableHeader()));

            foreach (var text in header)
            {
                row.Append(new TableCell(
                    new TableCellProperties(new Shading { Val = ShadingPatternValues.Clear, Color = "auto", Fill = HeaderFill }),
                    Paragraph(text, size, true, null, false, 0)));
            }

            table.Append(row);
        }

        foreach (var cells in rows)
        {
            var row = new TableRow();

            foreach (var (text, number) in cells)
            {
                var paragraph = Paragraph(text, size, false, null, false, 0);

                if (number)
                {
                    paragraph.ParagraphProperties!.Append(new Justification { Val = JustificationValues.Right });
                }

                row.Append(new TableCell(paragraph));
            }

            table.Append(row);
        }

        return table;
    }

    private static Paragraph Spacer() => Paragraph(string.Empty, 10, false, null, false, 0);

    private static Paragraph Paragraph(string? text, int size, bool bold, string? color, bool italic, int after, int before = 0)
    {
        var runProperties = new RunProperties(new RunFonts { Ascii = Font, HighAnsi = Font, ComplexScript = Font, EastAsia = Font });

        if (bold)
        {
            runProperties.Append(new Bold());
        }

        if (italic)
        {
            runProperties.Append(new Italic());
        }

        if (color is not null)
        {
            runProperties.Append(new Color { Val = color });
        }

        runProperties.Append(new FontSize { Val = size.ToString(CultureInfo.InvariantCulture) });

        return new Paragraph(
            new ParagraphProperties(new SpacingBetweenLines { Before = before.ToString(CultureInfo.InvariantCulture), After = after.ToString(CultureInfo.InvariantCulture) }),
            new Run(runProperties, new Text(text ?? string.Empty) { Space = SpaceProcessingModeValues.Preserve }));
    }
}
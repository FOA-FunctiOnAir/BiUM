using BiUM.Core.File;
using System;
using System.Globalization;
using System.Net;
using System.Text;

namespace BiUM.Specialized.Services.DynamicExporter;

public static class DynamicExportHtmlRenderer
{
    private const string Style = """
        body { font-family: 'DejaVu Sans', Arial, sans-serif; font-size: 10pt; color: #222; margin: 0; }
        h1 { font-size: 18pt; margin: 0 0 12px 0; color: #1F3A5F; }
        h2 { font-size: 13pt; margin: 18px 0 8px 0; color: #1F3A5F; border-bottom: 1px solid #D5DEEA; padding-bottom: 3px; }
        h3 { font-size: 11pt; margin: 14px 0 6px 0; color: #1F3A5F; }
        p { margin: 0 0 8px 0; line-height: 1.45; }
        p.note { color: #666; font-size: 8.5pt; font-style: italic; }
        table.data { border-collapse: collapse; width: 100%; margin: 4px 0 12px 0; font-size: 8.5pt; }
        table.data th { background: #E8EEF5; text-align: left; padding: 4px 5px; border: 1px solid #C9D3DF; }
        table.data td { padding: 3px 5px; border: 1px solid #DDE3EA; vertical-align: top; }
        table.data td.number { text-align: right; white-space: nowrap; }
        table.data tr:nth-child(even) td { background: #F7F9FB; }
        thead { display: table-header-group; }
        tr { page-break-inside: avoid; }
        .caption { font-weight: bold; margin: 8px 0 4px 0; }
        .metrics { margin: 4px 0 12px 0; }
        .metric { display: inline-block; min-width: 150px; margin: 0 10px 8px 0; padding: 8px 12px; border: 1px solid #D5DEEA; border-radius: 4px; background: #F7F9FB; vertical-align: top; }
        .metric .label { font-size: 8.5pt; color: #555; }
        .metric .value { font-size: 14pt; font-weight: bold; color: #1F3A5F; }
        .chart { margin: 6px 0 14px 0; page-break-inside: avoid; }
        """;

    public static string Render(DynamicExportDocument document, TimeZoneInfo timeZone)
    {
        var culture = DynamicExportValues.Culture(document);
        var builder = new StringBuilder();

        builder.Append("<!DOCTYPE html><html><head><meta charset=\"utf-8\"><style>").Append(Style).Append("</style></head><body>");
        builder.Append("<h1>").Append(Encode(document.Title)).Append("</h1>");

        foreach (var block in document.Blocks)
        {
            switch (block.Kind)
            {
                case DynamicExportBlockKind.Heading:
                    var level = Math.Clamp(block.Level + 1, 2, 3);

                    builder.Append(CultureInfo.InvariantCulture, $"<h{level}>{Encode(block.Text)}</h{level}>");

                    break;
                case DynamicExportBlockKind.Paragraph:
                    foreach (var paragraph in (block.Text ?? string.Empty).Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                    {
                        builder.Append("<p>").Append(Encode(paragraph)).Append("</p>");
                    }

                    break;
                case DynamicExportBlockKind.Note:
                    builder.Append("<p class=\"note\">").Append(Encode(block.Text)).Append("</p>");

                    break;
                case DynamicExportBlockKind.Metrics:
                    builder.Append("<div class=\"metrics\">");

                    foreach (var metric in block.Metrics)
                    {
                        builder.Append("<div class=\"metric\"><div class=\"label\">").Append(Encode(metric.Label)).Append("</div><div class=\"value\">").Append(Encode(metric.Value)).Append("</div></div>");
                    }

                    builder.Append("</div>");

                    break;
                case DynamicExportBlockKind.Table when block.Table is { } table:
                    AppendTable(builder, table, culture, timeZone);

                    break;
                case DynamicExportBlockKind.Chart when block.Chart is { Labels.Count: > 0 } chart:
                    if (!string.IsNullOrWhiteSpace(chart.Title))
                    {
                        builder.Append("<div class=\"caption\">").Append(Encode(chart.Title)).Append("</div>");
                    }

                    builder.Append("<div class=\"chart\">").Append(DynamicExportSvgChart.Render(chart, culture)).Append("</div>");

                    break;
            }
        }

        builder.Append("</body></html>");

        return builder.ToString();
    }

    private static void AppendTable(StringBuilder builder, DynamicExportTable table, CultureInfo culture, TimeZoneInfo timeZone)
    {
        if (!string.IsNullOrWhiteSpace(table.Title))
        {
            builder.Append("<div class=\"caption\">").Append(Encode(table.Title)).Append("</div>");
        }

        builder.Append("<table class=\"data\"><thead><tr>");

        foreach (var column in table.Columns)
        {
            builder.Append("<th>").Append(Encode(column.Label)).Append("</th>");
        }

        builder.Append("</tr></thead><tbody>");

        foreach (var row in table.Rows)
        {
            builder.Append("<tr>");

            for (var index = 0; index < table.Columns.Count; index++)
            {
                var value = index < row.Count ? row[index] : null;
                var number = value is not string && value is not bool && DynamicExportValues.TryNumber(value, out _);

                builder.Append(number ? "<td class=\"number\">" : "<td>").Append(Encode(DynamicExportValues.Text(value, table.Columns[index].Kind, culture, timeZone))).Append("</td>");
            }

            builder.Append("</tr>");
        }

        builder.Append("</tbody></table>");
    }

    private static string Encode(string? text) => WebUtility.HtmlEncode(text ?? string.Empty);
}

public sealed class DynamicExportPdfWriter : IDynamicExportWriter
{
    private readonly IFileService _fileService;

    public DynamicExportPdfWriter(IFileService fileService)
    {
        _fileService = fileService;
    }

    public string Format => DynamicExportFormats.Pdf;

    public string MimeType => "application/pdf";

    public byte[] Write(DynamicExportDocument document, TimeZoneInfo timeZone) => _fileService.HtmlToPdf(DynamicExportHtmlRenderer.Render(document, timeZone));
}
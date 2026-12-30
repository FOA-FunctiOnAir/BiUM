using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;

namespace BiUM.Specialized.Services.DynamicExporter;

public sealed class DynamicExportCsvWriter : IDynamicExportWriter
{
    public const char Separator = ';';

    public string Format => DynamicExportFormats.Csv;

    public string MimeType => "text/csv";

    public byte[] Write(DynamicExportDocument document, TimeZoneInfo timeZone)
    {
        var culture = DynamicExportValues.Culture(document);
        var tables = document.Tables
            .Concat(document.Blocks.Where(block => block.Chart is not null).Select(block => DynamicExportXlsxWriter.ChartTable(block.Chart!)))
            .ToList();

        using var stream = new MemoryStream();

        using (var writer = new StreamWriter(stream, new UTF8Encoding(true)) { NewLine = "\r\n" })
        {
            for (var index = 0; index < tables.Count; index++)
            {
                var table = tables[index];

                if (index > 0)
                {
                    writer.WriteLine();
                }

                if (tables.Count > 1 && !string.IsNullOrWhiteSpace(table.Title))
                {
                    writer.WriteLine(Quote(table.Title));
                }

                writer.WriteLine(Line(table.Columns.Select(column => column.Label)));

                foreach (var row in table.Rows)
                {
                    writer.WriteLine(Line(table.Columns.Select((column, position) => Value(position < row.Count ? row[position] : null, column.Kind, culture, timeZone))));
                }
            }
        }

        return stream.ToArray();
    }

    private static string Value(object? value, DynamicExportValueKind kind, CultureInfo culture, TimeZoneInfo timeZone)
    {
        switch (value)
        {
            case DateOnly date:
                return date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
            case DateTimeOffset instant:
                return Value(instant.UtcDateTime, kind, culture, timeZone);
            case DateTime time:
                var local = DynamicExportValues.ToLocal(time, timeZone);

                return kind == DynamicExportValueKind.Date || (kind != DynamicExportValueKind.DateTime && local.TimeOfDay == TimeSpan.Zero)
                    ? local.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)
                    : local.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture);
        }

        if (value is not string && value is not bool && DynamicExportValues.TryNumber(value, out var number))
        {
            return number.ToString("0.##########", culture);
        }

        return DynamicExportValues.Text(value, kind, culture, timeZone);
    }

    private static string Line(IEnumerable<string?> values) => string.Join(Separator, values.Select(Quote));

    private static string Quote(string? value)
    {
        var text = value ?? string.Empty;

        if (text.IndexOfAny([Separator, '"', '\r', '\n']) < 0 && !text.StartsWith(' ') && !text.EndsWith(' '))
        {
            return text;
        }

        return $"\"{text.Replace("\"", "\"\"")}\"";
    }
}
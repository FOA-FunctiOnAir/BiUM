using System;
using System.Collections.Generic;
using System.Linq;

namespace BiUM.Specialized.Services.DynamicExporter;

public enum DynamicExportValueKind
{
    Text,
    Integer,
    Decimal,
    Boolean,
    Date,
    DateTime
}

public enum DynamicExportBlockKind
{
    Heading,
    Paragraph,
    Metrics,
    Table,
    Chart,
    Note
}

public enum DynamicExportChartKind
{
    Bar,
    Line
}

public sealed class DynamicExportColumn
{
    public required string Label { get; init; }

    public DynamicExportValueKind Kind { get; init; } = DynamicExportValueKind.Text;
}

public sealed class DynamicExportTable
{
    public string? Title { get; init; }

    public required IReadOnlyList<DynamicExportColumn> Columns { get; init; }

    public required IReadOnlyList<IReadOnlyList<object?>> Rows { get; init; }
}

public sealed class DynamicExportMetric
{
    public required string Label { get; init; }

    public required string Value { get; init; }
}

public sealed class DynamicExportSeries
{
    public required string Name { get; init; }

    public required IReadOnlyList<decimal> Values { get; init; }
}

public sealed class DynamicExportChart
{
    public string? Title { get; init; }

    public DynamicExportChartKind Kind { get; init; } = DynamicExportChartKind.Bar;

    public required IReadOnlyList<string> Labels { get; init; }

    public required IReadOnlyList<DynamicExportSeries> Series { get; init; }
}

public sealed class DynamicExportBlock
{
    public required DynamicExportBlockKind Kind { get; init; }

    public string? Text { get; init; }

    public int Level { get; init; } = 1;

    public IReadOnlyList<DynamicExportMetric> Metrics { get; init; } = [];

    public DynamicExportTable? Table { get; init; }

    public DynamicExportChart? Chart { get; init; }

    public static DynamicExportBlock Heading(string text, int level = 1) => new() { Kind = DynamicExportBlockKind.Heading, Text = text, Level = Math.Clamp(level, 1, 3) };

    public static DynamicExportBlock Paragraph(string text) => new() { Kind = DynamicExportBlockKind.Paragraph, Text = text };

    public static DynamicExportBlock Note(string text) => new() { Kind = DynamicExportBlockKind.Note, Text = text };

    public static DynamicExportBlock Metric(IReadOnlyList<DynamicExportMetric> metrics) => new() { Kind = DynamicExportBlockKind.Metrics, Metrics = metrics };

    public static DynamicExportBlock Data(DynamicExportTable table) => new() { Kind = DynamicExportBlockKind.Table, Table = table };

    public static DynamicExportBlock Graph(DynamicExportChart chart) => new() { Kind = DynamicExportBlockKind.Chart, Chart = chart };
}

public sealed class DynamicExportDocument
{
    public required string Title { get; init; }

    public string Culture { get; init; } = "tr-TR";

    public string? TimeZoneId { get; init; }

    public List<DynamicExportBlock> Blocks { get; init; } = [];

    public int RowCount { get; init; }

    public int? SourceTotalCount { get; init; }

    public bool Truncated { get; init; }

    public IEnumerable<DynamicExportTable> Tables => Blocks.Where(block => block.Table is not null).Select(block => block.Table!);

    public bool IsSingleTable => Blocks.Count == 1 && Blocks[0].Table is not null;

    public static DynamicExportDocument FromRows(string title, IReadOnlyList<IDictionary<string, object?>> rows, bool truncated, int? sourceTotalCount)
    {
        var keys = rows.SelectMany(row => row.Keys).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        var table = new DynamicExportTable
        {
            Columns = keys.Select(key => new DynamicExportColumn { Label = key }).ToList(),
            Rows = rows.Select(row => (IReadOnlyList<object?>)keys.Select(key => row.TryGetValue(key, out var value) ? value : null).ToList()).ToList()
        };

        return new DynamicExportDocument
        {
            Title = title,
            Blocks = [DynamicExportBlock.Data(table)],
            RowCount = rows.Count,
            SourceTotalCount = sourceTotalCount,
            Truncated = truncated
        };
    }
}
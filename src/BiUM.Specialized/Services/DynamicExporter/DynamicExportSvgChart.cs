using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Net;
using System.Text;

namespace BiUM.Specialized.Services.DynamicExporter;

public static class DynamicExportSvgChart
{
    public const int Width = 680;
    public const int Height = 320;

    private const int Left = 70;
    private const int Right = 20;
    private const int Top = 20;
    private const int Ticks = 5;

    private static readonly string[] Colors = ["#2F6FB0", "#E0803A", "#3E9E6B", "#8C5BB5"];

    public static string Render(DynamicExportChart chart, CultureInfo culture)
    {
        var series = chart.Series.Take(Colors.Length).ToList();
        var labels = chart.Labels;
        var values = series.SelectMany(item => item.Values).DefaultIfEmpty(0).ToList();
        var minimum = Math.Min(0, values.Min());
        var maximum = Math.Max(0, values.Max());

        if (maximum == minimum)
        {
            maximum = minimum + 1;
        }

        var step = NiceStep((maximum - minimum) / Ticks);

        minimum = Math.Floor(minimum / step) * step;
        maximum = Math.Ceiling(maximum / step) * step;

        var rotate = labels.Count > 8 || labels.Any(label => label.Length > 12);
        var bottom = rotate ? 90 : 40;
        var legend = series.Count > 1 ? 24 : 0;
        var plotWidth = Width - Left - Right;
        var plotHeight = Height - Top - bottom - legend;
        var builder = new StringBuilder();

        double Y(decimal value) => Top + (double)((maximum - value) / (maximum - minimum)) * plotHeight;

        builder.Append(CultureInfo.InvariantCulture, $"<svg xmlns=\"http://www.w3.org/2000/svg\" width=\"{Width}\" height=\"{Height}\" viewBox=\"0 0 {Width} {Height}\" font-family=\"DejaVu Sans, Arial, sans-serif\" font-size=\"10\">");

        for (var tick = minimum; tick <= maximum; tick += step)
        {
            var y = Y(tick);

            builder.Append(CultureInfo.InvariantCulture, $"<line x1=\"{Left}\" y1=\"{y:0.##}\" x2=\"{Width - Right}\" y2=\"{y:0.##}\" stroke=\"#E3E3E3\"/>");
            builder.Append(CultureInfo.InvariantCulture, $"<text x=\"{Left - 6}\" y=\"{y + 3:0.##}\" text-anchor=\"end\" fill=\"#555\">{Escape(Short(tick, culture))}</text>");
        }

        builder.Append(CultureInfo.InvariantCulture, $"<line x1=\"{Left}\" y1=\"{Y(0):0.##}\" x2=\"{Width - Right}\" y2=\"{Y(0):0.##}\" stroke=\"#999\"/>");

        var slot = labels.Count == 0 ? plotWidth : (double)plotWidth / labels.Count;

        if (chart.Kind == DynamicExportChartKind.Line)
        {
            for (var index = 0; index < series.Count; index++)
            {
                var points = series[index].Values
                    .Take(labels.Count)
                    .Select((value, position) => $"{(Left + (slot * position) + (slot / 2)).ToString("0.##", CultureInfo.InvariantCulture)},{Y(value).ToString("0.##", CultureInfo.InvariantCulture)}");

                builder.Append(CultureInfo.InvariantCulture, $"<polyline fill=\"none\" stroke=\"{Colors[index]}\" stroke-width=\"2\" points=\"{string.Join(' ', points)}\"/>");
            }
        }
        else
        {
            var barWidth = Math.Max(1, (slot * 0.8) / Math.Max(1, series.Count));

            for (var index = 0; index < series.Count; index++)
            {
                for (var position = 0; position < labels.Count && position < series[index].Values.Count; position++)
                {
                    var value = series[index].Values[position];
                    var x = Left + (slot * position) + (slot * 0.1) + (barWidth * index);
                    var top = Y(Math.Max(0, value));
                    var height = Math.Max(0.5, Math.Abs(Y(value) - Y(0)));

                    builder.Append(CultureInfo.InvariantCulture, $"<rect x=\"{x:0.##}\" y=\"{top:0.##}\" width=\"{barWidth:0.##}\" height=\"{height:0.##}\" fill=\"{Colors[index]}\"/>");
                }
            }
        }

        var baseline = Top + plotHeight + 12;

        for (var position = 0; position < labels.Count; position++)
        {
            var x = Left + (slot * position) + (slot / 2);
            var label = Escape(labels[position].Length > 24 ? labels[position][..23] + "…" : labels[position]);

            builder.Append(rotate
                ? string.Create(CultureInfo.InvariantCulture, $"<text x=\"{x:0.##}\" y=\"{baseline:0.##}\" text-anchor=\"end\" fill=\"#333\" transform=\"rotate(-45 {x:0.##} {baseline:0.##})\">{label}</text>")
                : string.Create(CultureInfo.InvariantCulture, $"<text x=\"{x:0.##}\" y=\"{baseline:0.##}\" text-anchor=\"middle\" fill=\"#333\">{label}</text>"));
        }

        if (legend > 0)
        {
            var x = (double)Left;

            for (var index = 0; index < series.Count; index++)
            {
                builder.Append(CultureInfo.InvariantCulture, $"<rect x=\"{x:0.##}\" y=\"{Height - 16}\" width=\"10\" height=\"10\" fill=\"{Colors[index]}\"/>");
                builder.Append(CultureInfo.InvariantCulture, $"<text x=\"{x + 14:0.##}\" y=\"{Height - 7}\" fill=\"#333\">{Escape(series[index].Name)}</text>");
                x += 24 + (series[index].Name.Length * 6);
            }
        }

        builder.Append("</svg>");

        return builder.ToString();
    }

    private static decimal NiceStep(decimal raw)
    {
        if (raw <= 0)
        {
            return 1;
        }

        var magnitude = (decimal)Math.Pow(10, Math.Floor(Math.Log10((double)raw)));
        var fraction = raw / magnitude;
        var nice = fraction <= 1 ? 1 : fraction <= 2 ? 2 : fraction <= 5 ? 5 : 10;

        return nice * magnitude;
    }

    private static string Short(decimal value, CultureInfo culture)
    {
        var absolute = Math.Abs(value);
        var turkish = culture.TwoLetterISOLanguageName == "tr";

        return absolute >= 1_000_000_000 ? (value / 1_000_000_000).ToString("0.#", culture) + (turkish ? " Mr" : " B")
            : absolute >= 1_000_000 ? (value / 1_000_000).ToString("0.#", culture) + " M"
            : absolute >= 10_000 ? (value / 1_000).ToString("0.#", culture) + (turkish ? " B" : " K")
            : value.ToString("#,##0.##", culture);
    }

    private static string Escape(string text) => WebUtility.HtmlEncode(text);

    public static IReadOnlyList<string> Palette => Colors;
}
using BiUM.Core.Common.Utils;
using BiUM.Core.File;
using Microsoft.Extensions.DependencyInjection;
using System;
using System.Collections.Generic;
using System.Globalization;

namespace BiUM.Specialized.Services.DynamicExporter;

public static class DynamicExportFormats
{
    public const string Xlsx = "xlsx";

    public const string Csv = "csv";

    public const string Pdf = "pdf";

    public const string Docx = "docx";

    public static readonly IReadOnlyList<string> All = [Xlsx, Csv, Pdf, Docx];

    public static string Normalize(string? format) => string.IsNullOrWhiteSpace(format) ? Xlsx : format.Trim().TrimStart('.').ToLowerInvariant();

    public static bool IsDocument(string format) => format is Pdf or Docx;
}

public interface IDynamicExportWriter
{
    string Format { get; }

    string MimeType { get; }

    byte[] Write(DynamicExportDocument document, TimeZoneInfo timeZone);
}

public static class DynamicExportWriters
{
    public const string FormatNotSupportedMessage = "export_format_not_supported";

    public static IDynamicExportWriter? Find(string format, IServiceProvider serviceProvider) => DynamicExportFormats.Normalize(format) switch
    {
        DynamicExportFormats.Xlsx => new DynamicExportXlsxWriter(),
        DynamicExportFormats.Csv => new DynamicExportCsvWriter(),
        DynamicExportFormats.Docx => new DynamicExportDocxWriter(),
        DynamicExportFormats.Pdf when serviceProvider.GetService<IFileService>() is { } fileService => new DynamicExportPdfWriter(fileService),
        _ => null
    };
}

public static class DynamicExportValues
{
    public static CultureInfo Culture(DynamicExportDocument document)
    {
        try
        {
            return CultureInfo.GetCultureInfo(document.Culture);
        }
        catch (CultureNotFoundException)
        {
            return CultureInfo.InvariantCulture;
        }
    }

    public static DateTime ToLocal(DateTime value, TimeZoneInfo timeZone) => value.Kind == DateTimeKind.Utc ? UserTimeZone.ToUserTime(value, timeZone) : value;

    public static bool TryNumber(object? value, out decimal number)
    {
        number = 0;

        switch (value)
        {
            case null or string or bool or DateTime or DateTimeOffset or DateOnly or TimeOnly or TimeSpan:
                return false;
            case IConvertible convertible:
                try
                {
                    number = convertible.ToDecimal(CultureInfo.InvariantCulture);

                    return true;
                }
                catch (Exception ex) when (ex is FormatException or InvalidCastException or OverflowException)
                {
                    return false;
                }
            default:
                return false;
        }
    }

    public static string Text(object? value, DynamicExportValueKind kind, CultureInfo culture, TimeZoneInfo timeZone)
    {
        switch (value)
        {
            case null:
                return string.Empty;
            case string text:
                return text;
            case bool flag:
                return culture.TwoLetterISOLanguageName == "tr" ? (flag ? "Evet" : "Hayır") : (flag ? "Yes" : "No");
            case DateOnly date:
                return date.ToString("d", culture);
            case DateTimeOffset instant:
                return Text(instant.UtcDateTime, kind, culture, timeZone);
            case DateTime time:
                var local = ToLocal(time, timeZone);

                return kind == DynamicExportValueKind.Date || (kind != DynamicExportValueKind.DateTime && local.TimeOfDay == TimeSpan.Zero)
                    ? local.ToString("d", culture)
                    : local.ToString("g", culture);
            case TimeOnly time:
                return time.ToString("HH:mm", CultureInfo.InvariantCulture);
        }

        if (TryNumber(value, out var number))
        {
            return kind == DynamicExportValueKind.Integer || number == decimal.Truncate(number)
                ? number.ToString("#,##0", culture)
                : number.ToString("#,##0.00", culture);
        }

        return Convert.ToString(value, CultureInfo.InvariantCulture) ?? string.Empty;
    }
}
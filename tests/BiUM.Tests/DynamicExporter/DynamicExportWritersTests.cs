using BiUM.Core.File;
using BiUM.Specialized.Services.DynamicExporter;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Spreadsheet;
using Microsoft.Extensions.DependencyInjection;
using Moq;
using System.Text;
using Xunit;

namespace BiUM.Tests.DynamicExporter;

public sealed class DynamicExportWritersTests
{
    private static readonly TimeZoneInfo Istanbul = TimeZoneInfo.FindSystemTimeZoneById("Europe/Istanbul");

    [Fact]
    public void Find_ShouldReturnBuiltInWritersAndPdfOnlyWithFileService()
    {
        using var empty = new ServiceCollection().BuildServiceProvider();
        using var withFiles = new ServiceCollection().AddSingleton(Mock.Of<IFileService>()).BuildServiceProvider();

        Assert.IsType<DynamicExportXlsxWriter>(DynamicExportWriters.Find("XLSX", empty));
        Assert.IsType<DynamicExportCsvWriter>(DynamicExportWriters.Find(".csv", empty));
        Assert.IsType<DynamicExportDocxWriter>(DynamicExportWriters.Find("docx", empty));
        Assert.Null(DynamicExportWriters.Find("pdf", empty));
        Assert.IsType<DynamicExportPdfWriter>(DynamicExportWriters.Find("pdf", withFiles));
        Assert.Null(DynamicExportWriters.Find("odt", withFiles));
    }

    [Fact]
    public void XlsxWriter_ShouldWriteTypedCellsWithLabels()
    {
        var bytes = new DynamicExportXlsxWriter().Write(SingleTable(), Istanbul);

        using var stream = new MemoryStream(bytes);
        using var document = SpreadsheetDocument.Open(stream, false);

        var sheet = document.WorkbookPart!.Workbook.Descendants<Sheet>().Single();
        var rows = document.WorkbookPart.WorksheetParts.Single().Worksheet.Descendants<Row>().ToList();

        Assert.Equal("Müşteriler", sheet.Name!.Value);
        Assert.Equal(3, rows.Count);
        Assert.Equal(["Ad", "Tutar", "Tarih", "Kayıt zamanı"], rows[0].Elements<Cell>().Select(cell => cell.InnerText).ToArray());

        var cells = rows[1].Elements<Cell>().ToList();

        Assert.Equal("Ali", cells[0].InnerText);
        Assert.Equal(CellValues.Number, cells[1].DataType!.Value);
        Assert.Equal("1234.5", cells[1].CellValue!.Text);
        Assert.Equal(new DateTime(2026, 12, 28).ToOADate().ToString(System.Globalization.CultureInfo.InvariantCulture), cells[2].CellValue!.Text);
        Assert.Equal(new DateTime(2026, 12, 28, 13, 30, 0).ToOADate().ToString(System.Globalization.CultureInfo.InvariantCulture), cells[3].CellValue!.Text);
    }

    [Fact]
    public void XlsxWriter_ShouldWriteReportBlocksInOneSheet()
    {
        var bytes = new DynamicExportXlsxWriter().Write(Report(), Istanbul);

        using var stream = new MemoryStream(bytes);
        using var document = SpreadsheetDocument.Open(stream, false);

        var texts = document.WorkbookPart!.WorksheetParts.Single().Worksheet.Descendants<Cell>().Select(cell => cell.InnerText).ToList();

        Assert.Contains("Satış raporu", texts);
        Assert.Contains("Özet", texts);
        Assert.Contains("Toplam", texts);
        Assert.Contains("Ocak", texts);
        Assert.Contains("Veri BiBilen ile hazırlandı.", texts);
    }

    [Fact]
    public void CsvWriter_ShouldQuoteAndFormatValues()
    {
        var text = Encoding.UTF8.GetString(new DynamicExportCsvWriter().Write(SingleTable(), Istanbul));

        Assert.StartsWith("\uFEFF", text, StringComparison.Ordinal);
        Assert.Equal(
            "Ad;Tutar;Tarih;Kayıt zamanı\r\nAli;1234,5;2026-12-28;2026-12-28 13:30:00\r\n\"Veli; Can\";;;\r\n",
            text.TrimStart('\uFEFF'));
    }

    [Fact]
    public void DocxWriter_ShouldWriteHeadingsTablesAndCharts()
    {
        var bytes = new DynamicExportDocxWriter().Write(Report(), Istanbul);

        using var stream = new MemoryStream(bytes);
        using var document = WordprocessingDocument.Open(stream, false);

        var text = document.MainDocumentPart!.Document.Body!.InnerText;

        Assert.Contains("Satış raporu", text, StringComparison.Ordinal);
        Assert.Contains("Özet", text, StringComparison.Ordinal);
        Assert.Contains("Satışlar en çok ocakta arttı.", text, StringComparison.Ordinal);
        Assert.Contains("1.250", text, StringComparison.Ordinal);
        Assert.Contains("Şubat", text, StringComparison.Ordinal);
        Assert.Contains("█", text, StringComparison.Ordinal);
    }

    [Fact]
    public void HtmlRenderer_ShouldEscapeTextAndDrawCharts()
    {
        var html = DynamicExportHtmlRenderer.Render(Report(), Istanbul);

        Assert.Contains("<h1>Satış raporu</h1>", html, StringComparison.Ordinal);
        Assert.Contains("&lt;b&gt;", html, StringComparison.Ordinal);
        Assert.DoesNotContain("<b>", html, StringComparison.Ordinal);
        Assert.Contains("<svg", html, StringComparison.Ordinal);
        Assert.Contains("<rect", html, StringComparison.Ordinal);
        Assert.Contains("class=\"metric\"", html, StringComparison.Ordinal);
        Assert.Contains("<td class=\"number\">1.250</td>", html, StringComparison.Ordinal);
    }

    [Fact]
    public void PdfWriter_ShouldConvertRenderedHtml()
    {
        var files = new Mock<IFileService>();

        files.Setup(x => x.HtmlToPdf(It.IsAny<string>())).Returns([1, 2, 3]);

        var bytes = new DynamicExportPdfWriter(files.Object).Write(Report(), Istanbul);

        Assert.Equal([1, 2, 3], bytes);
        files.Verify(x => x.HtmlToPdf(It.Is<string>(html => html.Contains("Satış raporu", StringComparison.Ordinal))), Times.Once);
    }

    [Fact]
    public void SvgChart_ShouldDrawLinesForLineCharts()
    {
        var svg = DynamicExportSvgChart.Render(new DynamicExportChart
        {
            Kind = DynamicExportChartKind.Line,
            Labels = ["1", "2", "3"],
            Series = [new DynamicExportSeries { Name = "A", Values = [1, -2, 3] }, new DynamicExportSeries { Name = "B", Values = [0, 0, 0] }]
        }, System.Globalization.CultureInfo.GetCultureInfo("tr-TR"));

        Assert.Equal(2, svg.Split("<polyline").Length - 1);
        Assert.Contains(">B</text>", svg, StringComparison.Ordinal);
    }

    private static DynamicExportDocument SingleTable() => new()
    {
        Title = "Müşteriler",
        Blocks =
        [
            DynamicExportBlock.Data(new DynamicExportTable
            {
                Columns =
                [
                    new DynamicExportColumn { Label = "Ad" },
                    new DynamicExportColumn { Label = "Tutar", Kind = DynamicExportValueKind.Decimal },
                    new DynamicExportColumn { Label = "Tarih", Kind = DynamicExportValueKind.Date },
                    new DynamicExportColumn { Label = "Kayıt zamanı", Kind = DynamicExportValueKind.DateTime }
                ],
                Rows =
                [
                    ["Ali", 1234.5m, new DateOnly(2026, 12, 28), new DateTime(2026, 12, 28, 10, 30, 0, DateTimeKind.Utc)],
                    ["Veli; Can", null, null, null]
                ]
            })
        ]
    };

    private static DynamicExportDocument Report() => new()
    {
        Title = "Satış raporu",
        Blocks =
        [
            DynamicExportBlock.Heading("Özet"),
            DynamicExportBlock.Paragraph("Satışlar en çok ocakta arttı.\n<b>Kalın değil</b>"),
            DynamicExportBlock.Metric([new DynamicExportMetric { Label = "Toplam", Value = "2.000" }]),
            DynamicExportBlock.Graph(new DynamicExportChart
            {
                Title = "Aylara göre",
                Labels = ["Ocak", "Şubat"],
                Series = [new DynamicExportSeries { Name = "Tutar", Values = [1250, 750] }]
            }),
            DynamicExportBlock.Data(new DynamicExportTable
            {
                Title = "Aylar",
                Columns = [new DynamicExportColumn { Label = "Ay" }, new DynamicExportColumn { Label = "Tutar", Kind = DynamicExportValueKind.Integer }],
                Rows = [["Ocak", 1250], ["Şubat", 750]]
            }),
            DynamicExportBlock.Note("Veri BiBilen ile hazırlandı.")
        ]
    };
}
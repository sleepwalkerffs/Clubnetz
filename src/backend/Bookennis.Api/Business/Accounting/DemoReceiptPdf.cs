using System.Globalization;
using Bookennis.Api.Business.Demo;
using SkiaSharp;

namespace Bookennis.Api.Business.Accounting;

/// <summary>The till receipt of the demo club that a member sent to the treasurer.</summary>
internal static class DemoReceiptPdf
{
    private const float Width = 226;
    private const float Height = 300;

    public static byte[] Render(DemoExpenseClaim sample, DateOnly day)
    {
        using var stream = new MemoryStream();
        using (var document = SKDocument.CreatePdf(stream, PdfKit.Metadata(sample.FileName, sample.Supplier)))
        {
            var canvas = document.BeginPage(Width, Height);
            var amount = (sample.AmountCents / 100m).ToString("0.00", CultureInfo.InvariantCulture);
            PdfKit.Text(canvas, sample.Supplier, Width / 2, 44, 13, bold: true, align: SKTextAlign.Center);
            PdfKit.Text(canvas, day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), Width / 2, 62, 9, color: PdfKit.Muted, align: SKTextAlign.Center);
            PdfKit.Rule(canvas, 80, 20, Width - 20);
            PdfKit.Text(canvas, sample.Purpose, 20, 104, 9.5f);
            PdfKit.Text(canvas, amount, Width - 20, 122, 9.5f, align: SKTextAlign.Right);
            PdfKit.Rule(canvas, 140, 20, Width - 20);
            PdfKit.Text(canvas, sample.TotalLabel, 20, 164, 12, bold: true);
            PdfKit.Text(canvas, amount, Width - 20, 164, 12, bold: true, align: SKTextAlign.Right);
            document.EndPage();
        }

        return stream.ToArray();
    }
}

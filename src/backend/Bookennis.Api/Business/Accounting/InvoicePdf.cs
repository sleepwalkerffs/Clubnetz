using System.Globalization;
using Bookennis.Domain.Accounting;
using Bookennis.Shared.Utils;
using QRCoder;
using SkiaSharp;
using static Bookennis.Api.Business.Accounting.PdfKit;

namespace Bookennis.Api.Business.Accounting;

/// <summary>
/// What an invoice PDF shows besides the invoice: the club, the money account to pay to (its IBAN, or a US account and routing number) and
/// where the club is (formats, currency, paper).
/// </summary>
public record InvoicePdfData(Invoice Invoice, InvoiceSettings Settings, string ClubName, MoneyAccount Account, AccountingRegion Region)
{
    /// <summary>The formats of the club's country in the language of the invoice.</summary>
    public RegionalCulture Culture => Region.Culture(Invoice.German);

    /// <summary>The EPC QR code is a SEPA credit transfer: euros to an IBAN.</summary>
    public bool HasQrCode => Region.IsEuro && Account.Iban is not null;
}

/// <summary>
/// Draws an invoice as a PDF with SkiaSharp (A4, US Letter for US clubs): the club (address, ZVR or EIN), the recipient, the lines, the total,
/// the payment details (with an EPC QR code, "Zahlen mit Code", for euros to an IBAN) and the footer. Drafts and cancelled invoices are marked
/// across the page. The font (Lato) is embedded, so the PDF looks the same on every server.
/// </summary>
public static class InvoicePdf
{
    private sealed record Texts(
        string Invoice, string Number, string Date, string Due, string ServicePeriod, string Pos, string Description, string Quantity, string UnitPrice,
        string Amount, string Total, string PayTitle, string PayText, string Reference, string QrCaption, string Draft, string Cancelled, string Paid, string Page, string Zvr,
        string Ein, string AccountNumber, string RoutingNumber, string Beneficiary, string VatNumber, string Net, string Vat);

    private static readonly Texts German = new(
        "Rechnung", "Rechnungsnummer", "Rechnungsdatum", "Zahlbar bis", "Leistungszeitraum", "Pos.", "Beschreibung", "Menge", "Einzelpreis",
        "Betrag", "Gesamtbetrag", "Zahlung", "Bitte überweise den Gesamtbetrag bis {0} auf folgendes Konto:", "Verwendungszweck",
        "Zahlen mit Code: mit der Banking-App scannen", "ENTWURF", "STORNIERT", "BEZAHLT", "Seite {0} von {1}", "ZVR-Zahl",
        "EIN", "Kontonummer", "Routing Number", "Empfänger", "UID/Steuernummer", "Nettobetrag", "{0} USt. auf {1}");

    private static readonly Texts English = new(
        "Invoice", "Invoice number", "Invoice date", "Due", "Service period", "No.", "Description", "Qty", "Unit price",
        "Amount", "Total", "Payment", "Please transfer the total by {0} to this account:", "Reference",
        "Scan with your banking app to pay", "DRAFT", "CANCELLED", "PAID", "Page {0} of {1}", "ZVR",
        "EIN", "Account number", "Routing number", "Beneficiary", "VAT/tax number", "Net amount", "{0} VAT on {1}");

    public static byte[] Render(InvoicePdfData data)
    {
        var invoice = data.Invoice;
        var texts = invoice.German ? German : English;
        // The formats of the club's country in the language of the invoice: "€ 1.234,50" / "$1,234.50", "16.11.2026" / "Nov 16, 2026"
        var culture = data.Culture;

        using var stream = new MemoryStream();
        var metadata = Metadata($"{texts.Invoice} {invoice.Number ?? texts.Draft}", data.ClubName);

        // Two passes: the first counts the pages for "page 1 of 2"
        var pageCount = Draw(null, data, texts, culture, 0);
        using (var document = SKDocument.CreatePdf(stream, metadata))
            Draw(document, data, texts, culture, pageCount);

        return stream.ToArray();
    }

    private static int Draw(SKDocument? document, InvoicePdfData data, Texts texts, RegionalCulture culture, int pageCount)
    {
        var invoice = data.Invoice;
        var settings = data.Settings;
        var paper = PdfPaper.For(data.Region.IsUnitedStates);
        var (pageWidth, pageHeight, right) = (paper.Width, paper.Height, paper.Right);
        var page = 1;
        var bottomLimit = pageHeight - FooterHeight(settings, paper) - 40;
        using var recorder = document is null ? new SKPictureRecorder() : null;
        var canvas = document?.BeginPage(pageWidth, pageHeight) ?? recorder!.BeginRecording(new SKRect(0, 0, pageWidth, pageHeight));

        string Money(long cents) => culture.Money(cents);
        // Austria keeps "16.11.2026" in German and "16 Nov 2026" in English; the US "Nov 16, 2026"
        string Day(DateOnly date) => date.ToString(invoice.German && !culture.IsUnitedStates ? "dd.MM.yyyy" : culture.DayMonthNameYearPattern, culture);

        // ---------- head: the club on the left, the invoice details on the right ----------
        var y = Margin + 10;
        Text(canvas, data.ClubName, Margin, y, 16, bold: true, Accent);
        y += 18;
        // The club on the left half: the invoice details take the right one
        var headWidth = (right - Margin) / 2 - 10;
        foreach (var line in settings.Address.Split('\n').Concat(settings.Contact is { } contact ? [contact] : []).SelectMany(l => Wrap(l, headWidth, 9, bold: false)))
        {
            Text(canvas, line, Margin, y, 9, color: Muted);
            y += 12;
        }

        var detailY = Margin + 10;
        Text(canvas, texts.Invoice.ToUpper(culture), right, detailY, 20, bold: true, Ink, SKTextAlign.Right);
        detailY += 22;
        void Detail(string label, string value)
        {
            // A long value (service period) wraps under itself instead of running into its label
            var lines = Wrap(value, 100, 9, bold: true);
            Text(canvas, label, right - 110, detailY, 9, color: Muted, align: SKTextAlign.Right);
            foreach (var line in lines)
            {
                Text(canvas, line, right, detailY, 9, bold: true, Ink, SKTextAlign.Right);
                detailY += 13;
            }
        }
        Detail(texts.Number, invoice.Number ?? "—");
        Detail(texts.Date, Day(invoice.InvoiceDate));
        Detail(texts.Due, Day(invoice.DueDate));
        if (invoice.ServicePeriod is { } period)
            Detail(texts.ServicePeriod, period);
        // The register number of the club: the ZVR number in Austria, the EIN (Employer Identification Number) in the United States
        if (settings.ZvrNumber is { } zvr)
            Detail(data.Region.IsUnitedStates ? texts.Ein : texts.Zvr, zvr);
        if (settings.VatNumber is { } vatNumber)
            Detail(texts.VatNumber, vatNumber);

        // ---------- recipient ----------
        y = Math.Max(y, detailY) + 28;
        foreach (var line in Wrap(invoice.RecipientName, headWidth, 11, bold: true))
        {
            Text(canvas, line, Margin, y, 11, bold: true, Ink);
            y += 14;
        }
        foreach (var line in (invoice.RecipientAddress ?? "").Split('\n', StringSplitOptions.RemoveEmptyEntries))
        {
            Text(canvas, line, Margin, y, 10, color: Ink);
            y += 13;
        }

        // ---------- subject and notes ----------
        y += 22;
        if (invoice.Subject is { } subject)
        {
            foreach (var line in Wrap(subject, right - Margin, 13, bold: true))
            {
                Text(canvas, line, Margin, y, 13, bold: true, Ink);
                y += 18;
            }
        }
        var notesNeedPage = false;
        if (invoice.Notes is { } notes)
        {
            foreach (var line in notes.Split('\n').SelectMany(p => Wrap(p, right - Margin, 10, bold: false)))
            {
                if (y > bottomLimit)
                {
                    notesNeedPage = true;
                    break;
                }
                Text(canvas, line, Margin, y, 10, color: Ink);
                y += 13;
            }
            y += 6;
        }

        // ---------- lines ----------
        const float colPos = Margin;
        const float colText = Margin + 30;
        var colQty = right - 190;
        var colUnit = right - 95;
        var colAmount = right;
        void Header()
        {
            y += 8;
            Text(canvas, texts.Pos, colPos, y, 8.5f, bold: true, Muted);
            Text(canvas, texts.Description, colText, y, 8.5f, bold: true, Muted);
            Text(canvas, texts.Quantity, colQty, y, 8.5f, bold: true, Muted, SKTextAlign.Right);
            Text(canvas, texts.UnitPrice, colUnit, y, 8.5f, bold: true, Muted, SKTextAlign.Right);
            Text(canvas, texts.Amount, colAmount, y, 8.5f, bold: true, Muted, SKTextAlign.Right);
            y += 6;
            Rule(canvas, y, Margin, right);
            y += 14;
        }

        void NewPage(bool header = true)
        {
            Footer(canvas, settings, texts, page, pageCount, paper);
            Stamp(canvas, invoice, texts, paper);
            if (document is not null)
                document.EndPage();
            else
                recorder!.EndRecording().Dispose();
            page++;
            canvas = document?.BeginPage(pageWidth, pageHeight) ?? recorder!.BeginRecording(new SKRect(0, 0, pageWidth, pageHeight));
            y = Margin + 10;
            Text(canvas, $"{texts.Invoice} {invoice.Number ?? ""}", Margin, y, 10, bold: true, Muted);
            y += 10;
            if (header)
                Header();
            else
                y += 24;
        }

        // Notes longer than the page are cut (1,000 characters fit on a page): the lines start on the next one
        if (notesNeedPage)
            NewPage(header: false);
        Header();
        foreach (var line in invoice.Lines.OrderBy(l => l.Position))
        {
            var wrapped = Wrap(line.Text, colQty - colText - 40, 10, bold: false);
            if (y + wrapped.Count * 13 > bottomLimit)
                NewPage();

            Text(canvas, line.Position.ToString(CultureInfo.InvariantCulture), colPos, y, 10, color: Muted);
            var lineY = y;
            foreach (var part in wrapped)
            {
                Text(canvas, part, colText, lineY, 10, color: Ink);
                lineY += 13;
            }
            Text(canvas, line.Quantity.ToString(line.Quantity == decimal.Truncate(line.Quantity) ? "0" : "0.##", culture), colQty, y, 10, color: Ink, align: SKTextAlign.Right);
            Text(canvas, Money(line.UnitPriceCents), colUnit, y, 10, color: Ink, align: SKTextAlign.Right);
            Text(canvas, Money(line.TotalCents), colAmount, y, 10, color: Ink, align: SKTextAlign.Right);
            y = lineY + 5;
        }

        // The prices are gross: net amount and VAT by rate, then the total. An exempt line (0 %) is listed too
        var rates = invoice.Lines.Where(l => l.VatRateBp is not null).GroupBy(l => l.VatRateBp!.Value).OrderByDescending(g => g.Key)
            .Select(g => (Rate: g.Key, Gross: g.Sum(l => (long)l.TotalCents)))
            .Select(g => (g.Rate, g.Gross, Vat: Domain.Accounting.Vat.Included(g.Gross, g.Rate)))
            .ToList();
        if (y + rates.Count * 14 + 30 > bottomLimit)
            NewPage(header: false);

        Rule(canvas, y - 4, Margin, right);
        y += 12;
        if (rates.Count > 0)
        {
            Text(canvas, texts.Net, colUnit, y, 9.5f, color: Muted, align: SKTextAlign.Right);
            Text(canvas, Money(invoice.TotalCents - rates.Sum(r => r.Vat)), colAmount, y, 9.5f, color: Ink, align: SKTextAlign.Right);
            y += 14;
            foreach (var (rate, gross, vat) in rates)
            {
                var percent = (rate / 100m).ToString("0.##", culture) + " %";
                Text(canvas, string.Format(culture, texts.Vat, percent, Money(gross - vat)), colUnit, y, 9.5f, color: Muted, align: SKTextAlign.Right);
                Text(canvas, Money(vat), colAmount, y, 9.5f, color: Ink, align: SKTextAlign.Right);
                y += 14;
            }
            y += 4;
        }
        Text(canvas, texts.Total, colUnit, y, 12, bold: true, Ink, SKTextAlign.Right);
        Text(canvas, Money(invoice.TotalCents), colAmount, y, 12, bold: true, Ink, SKTextAlign.Right);
        y += 30;

        // ---------- payment with the QR code ----------
        const float qrSize = 92f;
        if (y + qrSize + 20 > bottomLimit)
            NewPage(header: false);

        // Without the QR code (other currencies, US accounts) the box is as high as its text
        var payText = Wrap(string.Format(culture, texts.PayText, Day(invoice.DueDate)), right - Margin - qrSize - 50, 9.5f, bold: false);
        var payLines = 2 + (data.Account.Iban is null ? 2 : settings.Bic is null ? 1 : 2);
        var boxTop = y - 14;
        var boxHeight = data.HasQrCode ? qrSize + 24 : 14 + 2 + 16 + payText.Count * 13 + 3 + payLines * 13 + 4;
        Box(canvas, new SKRect(Margin, boxTop, right, boxTop + boxHeight), Panel);

        var textX = Margin + 14;
        y += 2;
        Text(canvas, texts.PayTitle, textX, y, 11, bold: true, Ink);
        y += 16;
        foreach (var part in payText)
        {
            Text(canvas, part, textX, y, 9.5f, color: Ink);
            y += 13;
        }
        y += 3;
        void PayLine(string label, string value)
        {
            Text(canvas, label, textX, y, 9.5f, color: Muted);
            Text(canvas, value, textX + 95, y, 9.5f, bold: true, Ink);
            y += 13;
        }
        PayLine(texts.Beneficiary, data.ClubName);
        var account = data.Account;
        if (account.Iban is { } iban)
        {
            PayLine("IBAN", IbanNumber.Format(iban));
            if (settings.Bic is { } bic)
                PayLine("BIC", bic);
        }
        else
        {
            // A US bank account: what an ACH transfer or a wire needs
            PayLine(texts.AccountNumber, account.AccountNumber ?? "—");
            PayLine(texts.RoutingNumber, account.RoutingNumber ?? "—");
        }
        PayLine(texts.Reference, invoice.Number ?? "—");

        // The EPC QR code is a SEPA credit transfer in euros: no code for other currencies or a US account
        if (data.HasQrCode && invoice.Number is { } number && invoice.Status == InvoiceStatus.Issued)
        {
            var payload = EpcQrPayload.For(data.ClubName, account.Iban!, settings.Bic, invoice.TotalCents, number);
            DrawQr(canvas, payload, right - qrSize - 12, boxTop + 8, qrSize);
            Text(canvas, texts.QrCaption, right - 12, boxTop + qrSize + 18, 6.5f, color: Muted, align: SKTextAlign.Right);
        }

        Footer(canvas, settings, texts, page, pageCount, paper);
        Stamp(canvas, invoice, texts, paper);
        if (document is not null)
        {
            document.EndPage();
            document.Close();
        }
        else
            recorder!.EndRecording().Dispose();

        return page;
    }

    private static List<string> FooterLines(InvoiceSettings settings, PdfPaper paper)
        => settings.Footer is { } footer ? footer.Split('\n').SelectMany(p => Wrap(p, paper.Right - Margin, 8, bold: false)).ToList() : [];

    /// <summary>The footer grows upwards from above the page number: a long one takes room from the content, never runs off the page.</summary>
    private static float FooterHeight(InvoiceSettings settings, PdfPaper paper) => Math.Max(1, FooterLines(settings, paper).Count) * 10 + 60;

    private static void Footer(SKCanvas canvas, InvoiceSettings settings, Texts texts, int page, int pageCount, PdfPaper paper)
    {
        var y = paper.Height - FooterHeight(settings, paper) + 10;
        Rule(canvas, y - 12, Margin, paper.Right);
        foreach (var line in FooterLines(settings, paper))
        {
            Text(canvas, line, Margin, y, 8, color: Muted);
            y += 10;
        }
        if (pageCount > 1)
            Text(canvas, string.Format(CultureInfo.InvariantCulture, texts.Page, page, pageCount), paper.Right, paper.Height - 30, 8, color: Muted, align: SKTextAlign.Right);
    }

    /// <summary>Drafts, cancelled and paid invoices say so across the page: a draft is never mistaken for the real one.</summary>
    private static void Stamp(SKCanvas canvas, Invoice invoice, Texts texts, PdfPaper paper)
    {
        var (text, color) = invoice.Status switch
        {
            InvoiceStatus.Draft => (texts.Draft, new SKColor(0xDC, 0x26, 0x26, 0x40)),
            InvoiceStatus.Cancelled => (texts.Cancelled, new SKColor(0xDC, 0x26, 0x26, 0x50)),
            InvoiceStatus.Paid => (texts.Paid, new SKColor(0x05, 0x96, 0x69, 0x40)),
            _ => (null, SKColors.Transparent),
        };
        if (text is null)
            return;

        canvas.Save();
        canvas.RotateDegrees(-30, paper.Width / 2, paper.Height / 2);
        Text(canvas, text, paper.Width / 2, paper.Height / 2 + 30, 90, bold: true, color, SKTextAlign.Center);
        canvas.Restore();
    }

    private static void DrawQr(SKCanvas canvas, string payload, float x, float y, float size)
    {
        using var generator = new QRCodeGenerator();
        using var code = generator.CreateQrCode(payload, QRCodeGenerator.ECCLevel.M, forceUtf8: true);
        var matrix = code.ModuleMatrix;
        var cell = size / matrix.Count;
        using var white = new SKPaint { Color = SKColors.White };
        using var black = new SKPaint { Color = SKColors.Black, IsAntialias = false };
        canvas.DrawRect(new SKRect(x, y, x + size, y + size), white);
        for (var row = 0; row < matrix.Count; row++)
        {
            for (var column = 0; column < matrix[row].Count; column++)
            {
                if (matrix[row][column])
                    canvas.DrawRect(new SKRect(x + column * cell, y + row * cell, x + (column + 1) * cell + 0.2f, y + (row + 1) * cell + 0.2f), black);
            }
        }
    }
}

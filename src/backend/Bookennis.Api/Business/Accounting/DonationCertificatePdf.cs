using System.Globalization;
using Bookennis.Domain.Accounting;
using Bookennis.Shared.Controller.Shared;
using Bookennis.Shared.Utils;
using SkiaSharp;
using static Bookennis.Api.Business.Accounting.PdfKit;

namespace Bookennis.Api.Business.Accounting;

/// <summary>
/// The official form "Bestätigung über Geldzuwendungen/Mitgliedsbeitrag" (BMF letter of 7 November 2013, form for the bodies named in § 5
/// Abs. 1 Nr. 9 KStG) as one A4 page. Always in German. <b>The wording and the order are binding</b>: don't shorten or rephrase them, and don't
/// add thanks or advertising. The own number is allowed. It is printed and signed by hand.
/// </summary>
public static class DonationCertificatePdf
{
    private const float Size = 9.5f;
    private const float LineHeight = 12.5f;
    private static readonly RegionalCulture German = RegionalCulture.For(true, Country.Germany);

    public static byte[] Render(DonationCertificate certificate, DonationSettings settings, string clubName, DateOnly issuedOn)
    {
        using var stream = new MemoryStream();
        using (var document = SKDocument.CreatePdf(stream, Metadata($"Zuwendungsbestätigung {certificate.Number}", clubName)))
        {
            Draw(document.BeginPage(PdfPaper.A4.Width, PdfPaper.A4.Height), certificate, settings, clubName, issuedOn);
            document.EndPage();
            document.Close();
        }
        return stream.ToArray();
    }

    private static string Day(DateOnly date) => date.ToString("dd.MM.yyyy", CultureInfo.InvariantCulture);

    private static void Draw(SKCanvas canvas, DonationCertificate certificate, DonationSettings settings, string clubName, DateOnly issuedOn)
    {
        var right = PdfPaper.A4.Right;
        var width = right - Margin;
        var y = Margin;

        void Label(string text)
        {
            Text(canvas, text, Margin, y, 7.5f, color: Muted);
            y += 12;
        }
        void Paragraph(string text, float size = Size, bool bold = false, float indent = 0)
        {
            foreach (var line in text.Split('\n').SelectMany(p => Wrap(p, width - indent, size, bold)))
            {
                Text(canvas, line, Margin + indent, y, size, bold, Ink);
                y += size * LineHeight / Size;
            }
        }

        Text(canvas, $"Nr. {certificate.Number}", right, y, 8, color: Muted, align: SKTextAlign.Right);
        Label("Aussteller (Bezeichnung und Anschrift der steuerbegünstigten Einrichtung)");
        Paragraph($"{clubName}\n{settings.Address}", 10);

        y += 12;
        Paragraph("Bestätigung über Geldzuwendungen/Mitgliedsbeitrag", 13, bold: true);
        y += 2;
        Paragraph("im Sinne des § 10b des Einkommensteuergesetzes an eine der in § 5 Abs. 1 Nr. 9 des Körperschaftsteuergesetzes bezeichneten Körperschaften, Personenvereinigungen oder Vermögensmassen");

        y += 10;
        Label("Name und Anschrift des Zuwendenden:");
        Paragraph($"{certificate.DonorName}\n{certificate.DonorAddress}", 10);

        y += 10;
        var words = AmountInWords(certificate.AmountCents);
        var columnTwo = Margin + 125;
        var columnThree = right - 90;
        var top = y;
        Text(canvas, "Betrag der Zuwendung - in Ziffern -", Margin, y, 7.5f, color: Muted);
        Text(canvas, "- in Buchstaben -", columnTwo + 20, y, 7.5f, color: Muted);
        Text(canvas, "Tag der Zuwendung:", columnThree, y, 7.5f, color: Muted);
        y += 14;
        Text(canvas, German.Money(certificate.AmountCents), Margin, y, 11, bold: true, Ink);
        Text(canvas, Day(certificate.DonationDate), columnThree, y, 11, bold: true, Ink);
        var wordY = y;
        foreach (var line in Wrap(words, columnThree - columnTwo - 30, 10, bold: true))
        {
            Text(canvas, line, columnTwo + 20, wordY, 10, bold: true, Ink);
            wordY += 12;
        }
        y = Math.Max(y + 12, wordY) + 4;
        Rule(canvas, top - 12, Margin, right);
        Rule(canvas, y - 6, Margin, right);

        y += 12;
        Text(canvas, "Es handelt sich um den Verzicht auf Erstattung von Aufwendungen", Margin, y, Size);
        Check(canvas, right - 105, y, certificate.WaivedExpenses);
        Text(canvas, "Ja", right - 91, y, Size);
        Check(canvas, right - 55, y, !certificate.WaivedExpenses);
        Text(canvas, "Nein", right - 41, y, Size);
        y += 22;

        // The form has both sentences with boxes: the one that applies is checked
        var exempt = settings.NoticeKind == DonationNoticeKind.Exemption;
        Check(canvas, Margin, y, exempt);
        Paragraph(exempt
            ? $"Wir sind wegen Förderung {settings.Purposes} nach dem Freistellungsbescheid bzw. nach der Anlage zum Körperschaftsteuerbescheid des Finanzamtes {settings.TaxOffice}, StNr. {settings.TaxNumber}, vom {Day(settings.NoticeDate)} für den letzten Veranlagungszeitraum {settings.AssessmentPeriod} nach § 5 Abs. 1 Nr. 9 des Körperschaftsteuergesetzes von der Körperschaftsteuer und nach § 3 Nr. 6 des Gewerbesteuergesetzes von der Gewerbesteuer befreit."
            : "Wir sind wegen Förderung (Angabe des begünstigten Zwecks / der begünstigten Zwecke) nach dem Freistellungsbescheid bzw. nach der Anlage zum Körperschaftsteuerbescheid des Finanzamtes ……, StNr. ……, vom …… für den letzten Veranlagungszeitraum …… nach § 5 Abs. 1 Nr. 9 des Körperschaftsteuergesetzes von der Körperschaftsteuer und nach § 3 Nr. 6 des Gewerbesteuergesetzes von der Gewerbesteuer befreit.", indent: 18);
        y += 6;
        Check(canvas, Margin, y, !exempt);
        Paragraph(exempt
            ? "Die Einhaltung der satzungsmäßigen Voraussetzungen nach den §§ 51, 59, 60 und 61 AO wurde vom Finanzamt ……, StNr. …… mit Bescheid vom …… nach § 60a AO gesondert festgestellt. Wir fördern nach unserer Satzung (Angabe des begünstigten Zwecks / der begünstigten Zwecke)."
            : $"Die Einhaltung der satzungsmäßigen Voraussetzungen nach den §§ 51, 59, 60 und 61 AO wurde vom Finanzamt {settings.TaxOffice}, StNr. {settings.TaxNumber} mit Bescheid vom {Day(settings.NoticeDate)} nach § 60a AO gesondert festgestellt. Wir fördern nach unserer Satzung {settings.Purposes}.", indent: 18);

        y += 10;
        Paragraph($"Es wird bestätigt, dass die Zuwendung nur zur Förderung {settings.Purposes} verwendet wird.", bold: true);

        y += 10;
        Paragraph("Nur für steuerbegünstigte Einrichtungen, bei denen die Mitgliedsbeiträge steuerlich nicht abziehbar sind:", bold: true);
        y += 3;
        Check(canvas, Margin, y, !settings.FeesDeductible);
        Paragraph("Es wird bestätigt, dass es sich nicht um einen Mitgliedsbeitrag handelt, dessen Abzug nach § 10b Abs. 1 des Einkommensteuergesetzes ausgeschlossen ist.", indent: 18);

        y += 40;
        Text(canvas, $"{settings.Place}, {Day(issuedOn)}", Margin, y, 10);
        y += 5;
        Rule(canvas, y, Margin, right, Ink);
        y += 11;
        Label("(Ort, Datum und Unterschrift des Zuwendungsempfängers)");

        y += 8;
        Paragraph("Hinweis:", 8, bold: true);
        Paragraph("Wer vorsätzlich oder grob fahrlässig eine unrichtige Zuwendungsbestätigung erstellt oder veranlasst, dass Zuwendungen nicht zu den in der Zuwendungsbestätigung angegebenen steuerbegünstigten Zwecken verwendet werden, haftet für die entgangene Steuer (§ 10b Abs. 4 EStG, § 9 Abs. 3 KStG, § 9 Nr. 5 GewStG).", 8);
        y += 3;
        Paragraph("Diese Bestätigung wird nicht als Nachweis für die steuerliche Berücksichtigung der Zuwendung anerkannt, wenn das Datum des Freistellungsbescheides länger als 5 Jahre bzw. das Datum der Feststellung der Einhaltung der satzungsmäßigen Voraussetzungen nach § 60a Abs. 1 AO länger als 3 Jahre seit Ausstellung des Bescheides zurückliegt (§ 63 Abs. 5 AO).", 8);
    }

    /// <summary>Drawn, not a character: the embedded font has no boxes.</summary>
    private static void Check(SKCanvas canvas, float x, float baseline, bool isChecked)
    {
        using var paint = new SKPaint { Color = Ink, StrokeWidth = 0.9f, IsStroke = true, IsAntialias = true };
        var box = new SKRect(x, baseline - 8, x + 9, baseline + 1);
        canvas.DrawRect(box, paint);
        if (!isChecked)
            return;
        canvas.DrawLine(box.Left + 1.5f, box.Top + 1.5f, box.Right - 1.5f, box.Bottom - 1.5f, paint);
        canvas.DrawLine(box.Right - 1.5f, box.Top + 1.5f, box.Left + 1.5f, box.Bottom - 1.5f, paint);
    }

    /// <summary>"einhundertfünfzig Euro" or "einhundertfünfzig Euro und zwanzig Cent".</summary>
    public static string AmountInWords(long cents)
    {
        var (euros, rest) = Math.DivRem(cents, 100);
        var words = $"{(euros == 1 ? "ein" : InWords(euros))} Euro";
        return rest == 0 ? words : $"{words} und {(rest == 1 ? "ein" : InWords(rest))} Cent";
    }

    private static readonly string[] Small =
    [
        "null", "eins", "zwei", "drei", "vier", "fünf", "sechs", "sieben", "acht", "neun", "zehn", "elf", "zwölf",
        "dreizehn", "vierzehn", "fünfzehn", "sechzehn", "siebzehn", "achtzehn", "neunzehn",
    ];

    private static readonly string[] Tens = ["", "", "zwanzig", "dreißig", "vierzig", "fünfzig", "sechzig", "siebzig", "achtzig", "neunzig"];

    private static string InWords(long number)
    {
        // "ein" in front of another word: einhundert, eintausend, einundzwanzig
        static string Prefix(long n) => n == 1 ? "ein" : InWords(n);

        return number switch
        {
            < 20 => Small[number],
            < 100 => number % 10 == 0 ? Tens[number / 10] : $"{Prefix(number % 10)}und{Tens[number / 10]}",
            < 1000 => $"{Prefix(number / 100)}hundert{(number % 100 == 0 ? "" : InWords(number % 100))}",
            < 1_000_000 => $"{Thousands(number / 1000)}tausend{(number % 1000 == 0 ? "" : InWords(number % 1000))}",
            _ => $"{(number / 1_000_000 == 1 ? "eine Million" : $"{InWords(number / 1_000_000)} Millionen")}{(number % 1_000_000 == 0 ? "" : " " + InWords(number % 1_000_000))}",
        };

        // 101,000 is "einhunderteintausend", not "einhunderteinstausend"
        static string Thousands(long n)
        {
            var words = InWords(n);
            return words.EndsWith("eins", StringComparison.Ordinal) ? words[..^1] : words;
        }
    }
}

using System.Globalization;
using System.IO.Compression;
using System.Text;
using Bookennis.Api.Data;
using Bookennis.Api.Infrastructure;
using Bookennis.Api.Infrastructure.Audit;
using Bookennis.Domain.Accounting;
using Bookennis.Domain.Exceptions;
using Bookennis.Domain.User;
using Microsoft.EntityFrameworkCore;
using AccountingCategoryKind = Bookennis.Domain.Accounting.AccountingCategoryKind;
using AccountingEntryKind = Bookennis.Domain.Accounting.AccountingEntryKind;
using AccountingEntryStatus = Bookennis.Domain.Accounting.AccountingEntryStatus;

namespace Bookennis.Api.Business.Accounting;

public record AccountingFile(byte[] Data, string ContentType, string FileName);

/// <summary>Everything an export of a fiscal year for the tax adviser needs, active entries only.</summary>
public record AdviserExportData(
    string ClubName,
    FiscalYear Year,
    AccountingRegion Region,
    AccountingSettings Settings,
    IReadOnlyList<AccountingEntry> Entries,
    IReadOnlyDictionary<int, MoneyAccount> Accounts,
    IReadOnlyDictionary<int, AccountingCategory> Categories,
    IReadOnlyDictionary<int, string> CostCenters)
{
    internal static async Task<AdviserExportData> Load(AppDbContext context, int clubId, int fiscalYearId, CancellationToken cancellationToken)
    {
        var settings = await context.GetAccountingSettings(clubId, cancellationToken);
        var year = await context.GetFiscalYear(clubId, fiscalYearId, cancellationToken);
        return new AdviserExportData(
            await context.Clubs.Where(c => c.Id == clubId).Select(c => c.Name).SingleAsync(cancellationToken),
            year,
            await context.GetAccountingRegion(clubId, cancellationToken),
            settings,
            await context.ActiveEntries(clubId, year.Id, cancellationToken),
            await context.MoneyAccounts.AsNoTracking().Where(a => a.ClubId == clubId).ToDictionaryAsync(a => a.Id, cancellationToken),
            await context.AccountingCategories.AsNoTracking().Where(c => c.ClubId == clubId).ToDictionaryAsync(c => c.Id, cancellationToken),
            await context.CostCenters.AsNoTracking().Where(c => c.ClubId == clubId).ToDictionaryAsync(c => c.Id, c => c.Name, cancellationToken));
    }
}

/// <summary>The entries of a fiscal year as a DATEV posting batch (EXTF Buchungsstapel) for the tax adviser to import.</summary>
[AuditedRead]
public record ExportDatev(int ClubId, int FiscalYearId, DateTimeOffset Now) : IQuery<AccountingFile>
{
    public class Handler(AppDbContext context) : IRequestHandler<ExportDatev, AccountingFile>
    {
        public async Task<AccountingFile> Handle(ExportDatev request, CancellationToken cancellationToken)
        {
            var data = await AdviserExportData.Load(context, request.ClubId, request.FiscalYearId, cancellationToken);
            return new AccountingFile(DatevExport.Create(data, data.Region.LocalTime(request.Now)), "text/csv", $"EXTF_Buchungsstapel_{data.Year.Label.Replace('/', '-')}.csv");
        }
    }
}

/// <summary>
/// The DATEV format "Buchungsstapel", version 13 (developer.datev.de): Windows-1252, semicolons, texts in quotes, 125 columns. One row per
/// line of an entry: Konto = the money account, Gegenkonto = the category; S = money comes in, H = money goes out. The numbers are the ledger
/// numbers of the accounts and the numbers of the categories. Tax keys only for a German club that charges VAT.
/// </summary>
public static class DatevExport
{
    private const int ColumnCount = 125;
    private const int MinAccountLength = 4;
    private const int MaxAccountLength = 8;

    private static readonly CultureInfo German = CultureInfo.GetCultureInfo("de-DE");

    public static byte[] Create(AdviserExportData data, DateTime created)
    {
        var settings = data.Settings;
        if (settings.DatevConsultantNumber is not { } consultant || settings.DatevClientNumber is not { } client)
            throw new PreconditionException(AccountingErrorCode.AccountingDatevNumbersInvalid, "The numbers of the tax adviser are missing.");

        var length = AccountLength(data);
        var text = new StringBuilder();
        text.Append(Header(data, created, consultant, client, length)).Append("\r\n");
        text.Append(string.Join(';', ColumnNames())).Append("\r\n");
        foreach (var row in data.Entries.SelectMany(e => Rows(data, e)))
            text.Append(string.Join(';', row)).Append("\r\n");

        return CodePagesEncodingProvider.Instance.GetEncoding(1252)!.GetBytes(text.ToString());
    }

    /// <summary>Every account that was used needs a number, all of the same length: DATEV refuses the file otherwise.</summary>
    private static int AccountLength(AdviserExportData data)
    {
        var used = data.Entries.SelectMany(e => new[] { e.MoneyAccountId, e.ToMoneyAccountId ?? e.MoneyAccountId }).Distinct()
            .Select(id => (data.Accounts[id].Name, Number: data.Accounts[id].LedgerNumber))
            .Concat(data.Entries.SelectMany(e => e.Lines).Select(l => l.CategoryId).Distinct().Select(id => (data.Categories[id].Name, data.Categories[id].Number)))
            .ToList();

        static bool Fits(string? number) => number is { Length: >= MinAccountLength and <= MaxAccountLength } && number.All(char.IsAsciiDigit);
        var length = used.Where(u => Fits(u.Number)).GroupBy(u => u.Number!.Length).OrderByDescending(g => g.Count()).Select(g => g.Key).FirstOrDefault(MinAccountLength);
        var wrong = used.Where(u => !Fits(u.Number) || u.Number!.Length != length).Select(u => u.Name).Order(StringComparer.CurrentCulture).ToList();
        if (wrong.Count > 0)
        {
            var names = string.Join(", ", wrong.Take(10)) + (wrong.Count > 10 ? ", …" : "");
            throw new PreconditionException(AccountingErrorCode.AccountingDatevAccountsInvalid, [names], "Accounts without a number for DATEV.");
        }
        return length;
    }

    private static string Header(AdviserExportData data, DateTime created, int consultant, int client, int accountLength)
    {
        static string Date(DateOnly date) => date.ToString("yyyyMMdd", CultureInfo.InvariantCulture);
        string[] fields =
        [
            Quoted("EXTF"), "700", "21", Quoted("Buchungsstapel"), "13", created.ToString("yyyyMMddHHmmssfff", CultureInfo.InvariantCulture), "",
            Quoted(""), Quoted("Clubnetz"), Quoted(""),
            consultant.ToString(CultureInfo.InvariantCulture), client.ToString(CultureInfo.InvariantCulture),
            Date(data.Year.StartDate), accountLength.ToString(CultureInfo.InvariantCulture), Date(data.Year.StartDate), Date(data.Year.EndDate),
            Quoted($"Clubnetz {data.Year.Label}"), Quoted(""), "1", "0", "0", Quoted(data.Region.Currency.ToUpperInvariant()),
            "", Quoted(""), "", "", Quoted(""), "", "", Quoted(""), Quoted(""),
        ];
        return string.Join(';', fields);
    }

    private static IEnumerable<string[]> Rows(AdviserExportData data, AccountingEntry entry)
    {
        if (entry.Kind == AccountingEntryKind.Transfer)
        {
            // Money moves from the first account to the second: it comes in there
            yield return Row(data, entry, entry.TransferAmountCents ?? 0, comesIn: true, data.Accounts[entry.ToMoneyAccountId!.Value].LedgerNumber!, data.Accounts[entry.MoneyAccountId].LedgerNumber!, null, null);
            yield break;
        }

        foreach (var line in entry.Lines.OrderBy(l => l.Position))
        {
            var category = data.Categories[line.CategoryId];
            // A refund turns the direction around, the amount stays positive
            var comesIn = category.Kind == AccountingCategoryKind.Income == line.AmountCents > 0;
            yield return Row(data, entry, Math.Abs(line.AmountCents), comesIn, data.Accounts[entry.MoneyAccountId].LedgerNumber!, category.Number!,
                TaxKey(data, category.Kind, line.VatRateBp), line.CostCenterId is { } id ? data.CostCenters.GetValueOrDefault(id) : null);
        }
    }

    /// <summary>The usual DATEV tax keys: 3/2 for 19/7 % output tax, 9/8 for input tax.</summary>
    private static string? TaxKey(AdviserExportData data, AccountingCategoryKind kind, int? rateBp)
        => data.Region.Country != Country.Germany || !data.Settings.ChargesVat
            ? null
            : (kind, rateBp) switch
            {
                (AccountingCategoryKind.Income, 1900) => "3",
                (AccountingCategoryKind.Income, 700) => "2",
                (AccountingCategoryKind.Expense, 1900) => "9",
                (AccountingCategoryKind.Expense, 700) => "8",
                _ => null,
            };

    private static string[] Row(AdviserExportData data, AccountingEntry entry, int amountCents, bool comesIn, string account, string contra, string? taxKey, string? costCenter)
    {
        var row = new string[ColumnCount];
        Array.Fill(row, "");
        row[0] = (amountCents / 100m).ToString("0.00", German);
        row[1] = Quoted(comesIn ? "S" : "H");
        row[2] = Quoted(data.Region.Currency.ToUpperInvariant());
        row[6] = account;
        row[7] = contra;
        row[8] = Quoted(taxKey ?? "");
        row[9] = entry.Date.ToString("ddMM", CultureInfo.InvariantCulture);
        row[10] = Quoted(entry.Number.ToString(CultureInfo.InvariantCulture));
        // The payer's name can come from a bank line: nothing that a spreadsheet would run as a formula (an apostrophe would show in DATEV)
        var name = (entry.CounterpartyName is { } counterparty ? $"{counterparty}: {entry.Text}" : entry.Text).TrimStart('=', '+', '-', '@', ' ');
        row[13] = Quoted(name.Length > 60 ? name[..60] : name);
        row[36] = Quoted(CostCenter(costCenter));
        // Not fixed: the tax adviser can still correct it
        row[113] = "0";
        return row;
    }

    /// <summary>A cost center is letters, digits and spaces in DATEV, at most 36.</summary>
    private static string CostCenter(string? name)
    {
        var clean = new string((name ?? "").Where(c => char.IsLetterOrDigit(c) || c is ' ' or '_').ToArray()).Trim();
        return clean.Length > 36 ? clean[..36] : clean;
    }

    private static string Quoted(string text)
        => "\"" + string.Join(' ', text.Split((char[]?)['\r', '\n', '\t'], StringSplitOptions.RemoveEmptyEntries)).Replace("\"", "\"\"") + "\"";

    /// <summary>The second line of the file, with the names exactly as DATEV has them.</summary>
    private static IEnumerable<string> ColumnNames()
    {
        IEnumerable<string> Pairs(string kind, string separator, int count) => Enumerable.Range(1, count).SelectMany(n => new[] { $"{kind} - Art {n}", $"{kind}{separator}- Inhalt {n}" });

        return "Umsatz (ohne Soll/Haben-Kz);Soll/Haben-Kennzeichen;WKZ Umsatz;Kurs;Basis-Umsatz;WKZ Basis-Umsatz;Konto;Gegenkonto (ohne BU-Schlüssel);BU-Schlüssel;Belegdatum;Belegfeld 1;Belegfeld 2;Skonto;Buchungstext;Postensperre;Diverse Adressnummer;Geschäftspartnerbank;Sachverhalt;Zinssperre;Beleglink".Split(';')
            .Concat(Pairs("Beleginfo", " ", 8))
            .Concat("KOST1 - Kostenstelle;KOST2 - Kostenstelle;Kost-Menge;EU-Land u. UStID (Bestimmung);EU-Steuersatz (Bestimmung);Abw. Versteuerungsart;Sachverhalt L+L;Funktionsergänzung L+L;BU 49 Hauptfunktionstyp;BU 49 Hauptfunktionsnummer;BU 49 Funktionsergänzung".Split(';'))
            .Concat(Pairs("Zusatzinformation", "", 20))
            .Concat("Stück;Gewicht;Zahlweise;Forderungsart;Veranlagungsjahr;Zugeordnete Fälligkeit;Skontotyp;Auftragsnummer;Buchungstyp;USt-Schlüssel (Anzahlungen);EU-Land (Anzahlungen);Sachverhalt L+L (Anzahlungen);EU-Steuersatz (Anzahlungen);Erlöskonto (Anzahlungen);Herkunft-Kz;Buchungs GUID;KOST-Datum;SEPA-Mandatsreferenz;Skontosperre;Gesellschaftername;Beteiligtennummer;Identifikationsnummer;Zeichnernummer;Postensperre bis;Bezeichnung SoBil-Sachverhalt;Kennzeichen SoBil-Buchung;Festschreibung;Leistungsdatum;Datum Zuord. Steuerperiode;Fälligkeit;Generalumkehr (GU);Steuersatz;Land;Abrechnungsreferenz;BVV-Position;EU-Land u. UStID (Ursprung);EU-Steuersatz (Ursprung);Abw. Skontokonto".Split(';'));
    }
}

/// <summary>The journal of a fiscal year as a plain CSV: for a tax adviser whose program is not DATEV and maps the columns on import.</summary>
[AuditedRead]
public record ExportJournalCsv(int ClubId, int FiscalYearId) : IQuery<AccountingFile>
{
    public class Handler(AppDbContext context, IUserLanguageAccessor languageAccessor) : IRequestHandler<ExportJournalCsv, AccountingFile>
    {
        public async Task<AccountingFile> Handle(ExportJournalCsv request, CancellationToken cancellationToken)
        {
            var data = await AdviserExportData.Load(context, request.ClubId, request.FiscalYearId, cancellationToken);
            var german = languageAccessor.GetCultureInfo().TwoLetterISOLanguageName == "de";
            var csv = new AccountingCsv(data.Region, german);
            csv.Row(german
                ? ["Nummer", "Datum", "Text", "Gegenüber", "Konto", "Kontonummer", "Gegenkonto", "Gegenkontonummer", "Kostenstelle", "Eingang", "Ausgang", "USt-Satz", "USt-Betrag", "Währung"]
                : ["Number", "Date", "Text", "Counterparty", "Account", "Account number", "Contra account", "Contra account number", "Cost center", "In", "Out", "VAT rate", "VAT amount", "Currency"]);

            foreach (var entry in data.Entries)
            {
                var account = data.Accounts[entry.MoneyAccountId];
                if (entry.Kind == AccountingEntryKind.Transfer)
                {
                    var to = data.Accounts[entry.ToMoneyAccountId!.Value];
                    csv.Row([csv.Number(entry.Number), csv.Date(entry.Date), entry.Text, entry.CounterpartyName, account.Name, account.LedgerNumber, to.Name, to.LedgerNumber, "",
                        "", csv.Amount(entry.TransferAmountCents ?? 0), "", "", data.Region.Currency.ToUpperInvariant()], amounts: [9, 10, 12]);
                    continue;
                }

                foreach (var line in entry.Lines.OrderBy(l => l.Position))
                {
                    var category = data.Categories[line.CategoryId];
                    var income = category.Kind == AccountingCategoryKind.Income;
                    csv.Row([csv.Number(entry.Number), csv.Date(entry.Date), entry.Text, entry.CounterpartyName, account.Name, account.LedgerNumber, category.Name, category.Number,
                        line.CostCenterId is { } id ? data.CostCenters.GetValueOrDefault(id) : "", income ? csv.Amount(line.AmountCents) : "", income ? "" : csv.Amount(line.AmountCents),
                        line.VatRateBp is { } rate ? csv.Percent(rate) : "", line.VatRateBp is null ? "" : csv.Amount(Vat.Included(line.AmountCents, line.VatRateBp)), data.Region.Currency.ToUpperInvariant()],
                        amounts: [9, 10, 12]);
                }
            }
            return new AccountingFile(csv.ToBytes(), "text/csv", $"{(german ? "Journal" : "Journal")} {data.Year.Label.Replace('/', '-')}.csv");
        }
    }
}

/// <summary>A CSV Excel opens with a double click: UTF-8 with BOM, semicolons where the decimal sign is a comma.</summary>
public class AccountingCsv(AccountingRegion region, bool german)
{
    private readonly CultureInfo culture = region.IsUnitedStates ? CultureInfo.GetCultureInfo("en-US") : german ? CultureInfo.GetCultureInfo("de-DE") : region.Culture(false);
    private readonly StringBuilder text = new();

    private char Separator => region.IsUnitedStates ? ',' : ';';

    public string Number(int value) => value.ToString(CultureInfo.InvariantCulture);
    public string Date(DateOnly date) => date.ToString(region.IsUnitedStates ? "MM/dd/yyyy" : "dd.MM.yyyy", CultureInfo.InvariantCulture);
    public string Amount(long cents) => (cents / 100m).ToString("0.00", culture);
    public string Percent(int rateBp) => (rateBp / 100m).ToString("0.##", culture);

    /// <summary><paramref name="amounts"/>: the columns with numbers. Everything else is text somebody typed: a formula in it must not run in Excel.</summary>
    public void Row(IReadOnlyList<string?> cells, params int[] amounts)
        => text.AppendJoin(Separator, cells.Select((cell, i) => Cell(cell ?? "", amounts.Contains(i)))).Append("\r\n");

    public byte[] ToBytes() => [.. Encoding.UTF8.Preamble, .. Encoding.UTF8.GetBytes(text.ToString())];

    private static string Cell(string value, bool isNumber)
    {
        if (!isNumber && value.Length > 0 && value[0] is '=' or '+' or '-' or '@' or '\t' or '\r')
            value = "'" + value;
        return value.AsSpan().IndexOfAny(";,\"\r\n") >= 0 ? "\"" + value.Replace("\"", "\"\"") + "\"" : value;
    }
}

/// <summary>All receipts of a fiscal year in a ZIP, named after the number of their entry, with a list of them.</summary>
[AuditedRead]
public record ExportReceipts(int ClubId, int FiscalYearId) : IQuery<ExportReceiptsResult>
{
    public class Handler(AppDbContext context, IUserLanguageAccessor languageAccessor) : IRequestHandler<ExportReceipts, ExportReceiptsResult>
    {
        public async Task<ExportReceiptsResult> Handle(ExportReceipts request, CancellationToken cancellationToken)
        {
            var year = await context.GetFiscalYear(request.ClubId, request.FiscalYearId, cancellationToken);
            var german = languageAccessor.GetCultureInfo().TwoLetterISOLanguageName == "de";
            var receipts = await (
                from receipt in context.AccountingReceipts
                join entry in context.AccountingEntries on receipt.EntryId equals entry.Id
                where receipt.ClubId == request.ClubId && entry.FiscalYearId == year.Id
                orderby entry.Number, receipt.Id
                select new { receipt.Id, receipt.FileName, entry.Number, entry.Date, entry.Text, entry.Status }
            ).ToListAsync(cancellationToken);

            var csv = new AccountingCsv(await context.GetAccountingRegion(request.ClubId, cancellationToken), german);
            csv.Row(german ? ["Nummer", "Datum", "Text", "Status", "Datei"] : ["Number", "Date", "Text", "Status", "File"]);

            // On disk, not in memory: the receipts of a year can be hundreds of megabytes. The file goes away when the download is done
            var file = new FileStream(Path.Combine(Path.GetTempPath(), $"clubnetz-receipts-{Guid.NewGuid():N}.zip"), FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None, 81920,
                FileOptions.DeleteOnClose | FileOptions.Asynchronous);
            try
            {
                await using (var zip = new ZipArchive(file, ZipArchiveMode.Create, leaveOpen: true))
                {
                    foreach (var receipt in receipts)
                    {
                        var name = $"{receipt.Number:0000}_{receipt.Id}_{Safe(receipt.FileName)}";
                        // Photos and PDFs are compressed already
                        var content = await context.Set<AccountingReceiptContent>().AsNoTracking().Where(c => c.AccountingReceiptId == receipt.Id).Select(c => c.Data).SingleAsync(cancellationToken);
                        await using (var target = await zip.CreateEntry(name, CompressionLevel.NoCompression).OpenAsync(cancellationToken))
                            await target.WriteAsync(content, cancellationToken);
                        csv.Row([csv.Number(receipt.Number), csv.Date(receipt.Date), receipt.Text, receipt.Status == AccountingEntryStatus.Cancelled ? german ? "storniert" : "cancelled" : "", name]);
                    }

                    await using var list = await zip.CreateEntry(german ? "Belegliste.csv" : "Receipts.csv").OpenAsync(cancellationToken);
                    await list.WriteAsync(csv.ToBytes(), cancellationToken);
                }
                file.Position = 0;
                return new ExportReceiptsResult(file, $"{(german ? "Belege" : "Receipts")} {year.Label.Replace('/', '-')}.zip");
            }
            catch
            {
                await file.DisposeAsync();
                throw;
            }
        }

        private static string Safe(string name) => string.Concat(name.Select(c => char.IsLetterOrDigit(c) || c is '.' or '-' or '_' or ' ' ? c : '_'));
    }
}

/// <summary>The caller (MVC) closes the stream after sending it, which deletes the file.</summary>
public record ExportReceiptsResult(Stream Stream, string FileName);

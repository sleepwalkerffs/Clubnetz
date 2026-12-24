using System.Globalization;
using System.Text;
using System.Xml;
using System.Xml.Linq;
using Bookennis.Api.Business.Accounting;
using Bookennis.Api.Config;
using Bookennis.Api.Data;
using Bookennis.Domain.Accounting;
using Bookennis.Domain.Clubs;
using Bookennis.Domain.User;
using Bookennis.Shared.Controller.Accounting;
using Fusonic.Extensions.Common.Entities;
using Fusonic.Extensions.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;
using AccountingEntryStatus = Bookennis.Domain.Accounting.AccountingEntryStatus;
using AccountingProposalStatus = Bookennis.Domain.Accounting.AccountingProposalStatus;
using BankRuleDirection = Bookennis.Domain.Accounting.BankRuleDirection;
using BankTransactionStatus = Bookennis.Domain.Accounting.BankTransactionStatus;
using ExpenseClaimStatus = Bookennis.Domain.Accounting.ExpenseClaimStatus;
using InvoiceStatus = Bookennis.Domain.Accounting.InvoiceStatus;
using MoneyAccountKind = Bookennis.Domain.Accounting.MoneyAccountKind;

namespace Bookennis.Api.Business.Demo;

/// <summary>The sample bank statement (camt.053) as a file, for the money account <c>MoneyAccountId</c>.</summary>
public record DemoBankStatementFile(string FileName, byte[] Data, int MoneyAccountId)
{
    public const string ContentType = "application/xml";
}

/// <summary>
/// Imports the sample bank statement with one click. Only in the public demo (404 elsewhere). The sample is put back to its start first
/// (<see cref="CreateDemoBankStatement"/>), so every visitor finds open lines.
/// </summary>
public record ImportDemoBankStatement(int ClubId, int UserId, DateTimeOffset Now) : ICommand<BankImportResultDto>
{
    public class Handler(IMediator mediator) : IRequestHandler<ImportDemoBankStatement, BankImportResultDto>
    {
        public async Task<BankImportResultDto> Handle(ImportDemoBankStatement request, CancellationToken cancellationToken)
        {
            var file = await mediator.Send(new CreateDemoBankStatement(request.ClubId), cancellationToken);
            return await mediator.Send(new ImportBankStatement(request.ClubId, request.UserId, file.MoneyAccountId, file.FileName, file.Data, null, request.Now), cancellationToken);
        }
    }
}

/// <summary>
/// The sample bank statement of a demo club, made from its books of today: the last 30 days of the bank account, the invoices that were paid,
/// the announced fees, lines for the bank rules and two that nothing fits. Its closing balance is the one of the books once every line is booked.
/// <para>
/// Puts the sample back to its start first: what earlier visitors booked from it is <b>deleted</b> (real books only cancel entries), the
/// invoices and suggestions are open again. So it runs in the public demo only (404 elsewhere), whose database holds no real club.
/// </para>
/// </summary>
public record CreateDemoBankStatement(int ClubId) : ICommand<DemoBankStatementFile>
{
    public class Handler(AppDbContext context, AppSettings appSettings) : IRequestHandler<CreateDemoBankStatement, DemoBankStatementFile>
    {
        public async Task<DemoBankStatementFile> Handle(CreateDemoBankStatement request, CancellationToken cancellationToken)
        {
            if (!appSettings.Demo.Enabled)
                throw new EntityNotFoundException(typeof(DemoBankSample));

            await context.LockAccounting(request.ClubId, cancellationToken);
            var club = await context.Clubs.AsNoTracking().SingleRequiredAsync(c => c.Id == request.ClubId, cancellationToken);
            // Not by name: a visitor who is admin may have renamed the club
            var sample = (club.Country == Country.UnitedStates ? DemoContent.UnitedStates : DemoContent.Europe).BankSample;
            var settings = await context.GetAccountingSettings(request.ClubId, cancellationToken);
            var account = await context.MoneyAccounts.AsNoTracking()
                              .Where(a => a.ClubId == request.ClubId && a.Kind == MoneyAccountKind.Bank && !a.IsArchived)
                              .OrderByDescending(a => a.Id == settings.BankMoneyAccountId).ThenBy(a => a.Id)
                              .FirstOrDefaultAsync(cancellationToken)
                          ?? throw new EntityNotFoundException(typeof(MoneyAccount));

            // The first invoice of each recipient is the seeded one, it also tells the day of the seed
            var recipients = sample.Invoices.Select(i => i.Recipient).ToList();
            var invoices = (await context.Invoices.AsNoTracking()
                    .Where(i => i.ClubId == request.ClubId && i.Number != null && recipients.Contains(i.RecipientName))
                    .Select(i => new { i.Id, i.RecipientName, i.InvoiceDate, i.Number })
                    .ToListAsync(cancellationToken))
                .GroupBy(i => i.RecipientName).ToDictionary(g => g.Key, g => g.MinBy(i => i.Id)!);
            var feeOrders = await context.MembershipOrders.Where(o => o.ClubId == request.ClubId && o.Note == sample.FeeNote).Select(o => o.Id).ToListAsync(cancellationToken);
            var feeKeys = feeOrders.ConvertAll(id => AccountingProposal.Key("membership-order", id));

            await Reset(request.ClubId, sample, invoices.Values.Select(i => i.Id).ToList(), feeKeys, cancellationToken);

            var seededOn = invoices.Count > 0
                ? invoices.Values.Max(i => i.InvoiceDate.AddDays(sample.Invoices.Single(s => s.Recipient == i.RecipientName).DaysAgo))
                : ClubTimeZone.Today(club.TimeZone);
            var year = await context.FiscalYears.AsNoTracking().SingleRequiredAsync(y => y.ClubId == request.ClubId && y.StartDate <= seededOn && seededOn <= y.EndDate, cancellationToken);

            var lines = new List<BankStatementLine>();
            foreach (var data in sample.Invoices)
            {
                if (data.PaidDaysAgo is { } daysAgo && invoices.TryGetValue(data.Recipient, out var invoice))
                    Add(DemoBankStatement.DayOf(seededOn, daysAgo, year.StartDate), data.AmountCents, data.Recipient, $"{invoice.Number} {data.Subject}", $"I{invoice.Id}");
            }

            foreach (var fee in await context.AccountingProposals.AsNoTracking().Where(p => p.ClubId == request.ClubId && feeKeys.Contains(p.SourceKey)).ToListAsync(cancellationToken))
                Add(fee.Date, fee.AmountCents, fee.CounterpartyName, fee.Text, $"F{fee.Id}");

            for (var i = 0; i < sample.Lines.Length; i++)
            {
                var line = sample.Lines[i];
                Add(DemoBankStatement.DayOf(seededOn, line.DaysAgo, year.StartDate), line.AmountCents, line.Counterparty, line.Reference, $"L{i}");
            }

            // What the books say after every line above is booked; the entries below are in the books already
            var closing = (await BankMapper.BalanceAt(context, request.ClubId, account.Id, seededOn, cancellationToken) ?? 0) + lines.Sum(l => l.AmountCents);

            var from = seededOn.AddDays(-DemoBankStatement.Days) is var start && start > year.StartDate ? start : year.StartDate;
            var kinds = await context.CategoryKinds(request.ClubId, cancellationToken);
            // Not the ones another statement (a visitor's own file) has matched already
            var entries = await context.AccountingEntries.AsNoTracking().Include(e => e.Lines)
                .Where(e => e.ClubId == request.ClubId && e.Status == AccountingEntryStatus.Active && e.Date >= from && e.Date <= seededOn
                            && (e.MoneyAccountId == account.Id || e.ToMoneyAccountId == account.Id)
                            && !context.BankTransactions.Any(t => t.EntryId == e.Id && t.MoneyAccountId == account.Id))
                .ToListAsync(cancellationToken);
            foreach (var entry in entries)
                Add(entry.Date, entry.EffectOn(account.Id, id => kinds[id]), entry.CounterpartyName, entry.Text, $"{DemoBankStatement.EntryReference}{entry.Id}");

            var statement = new BankStatement(account.Iban, closing - lines.Sum(l => l.AmountCents), closing, seededOn, lines.OrderBy(l => l.BookingDate).ToList());
            return new DemoBankStatementFile(sample.FileName, DemoBankStatement.ToCamt(statement, account.AccountNumber, club.Name, club.Currency, from), account.Id);

            void Add(DateOnly day, long amountCents, string? counterparty, string reference, string bankReference)
            {
                if (amountCents != 0)
                    lines.Add(new BankStatementLine(day, day, amountCents, counterparty, null, reference, DemoBankStatement.ReferencePrefix + bankReference));
            }
        }

        private async Task Reset(int clubId, DemoBankSample sample, List<int> invoiceIds, List<string> feeKeys, CancellationToken cancellationToken)
        {
            // By the reference of the bank: also the lines of a downloaded file somebody imported under another name
            var sampleLines = await context.BankTransactions.AsNoTracking()
                .Where(t => t.ClubId == clubId && t.BankReference != null && t.BankReference.StartsWith(DemoBankStatement.ReferencePrefix))
                .Join(context.BankStatementImports, t => t.ImportId, i => i.Id, (t, i) => new { t.Id, t.EntryId, t.BankReference, t.ImportId, i.ImportedAt })
                .ToListAsync(cancellationToken);

            // Booked from the sample: the money of the invoices and fees, and what was made from the other lines. Entries that were in the
            // books before the import stay, a visitor may have matched a line with one of them.
            var booked = await context.Invoices.Where(i => invoiceIds.Contains(i.Id) && i.EntryId != null).Select(i => i.EntryId!.Value).ToListAsync(cancellationToken);
            booked.AddRange(await context.AccountingProposals.Where(p => p.ClubId == clubId && feeKeys.Contains(p.SourceKey) && p.EntryId != null).Select(p => p.EntryId!.Value).ToListAsync(cancellationToken));
            var matched = sampleLines
                .Where(l => l.EntryId is not null && !l.BankReference!.StartsWith(DemoBankStatement.ReferencePrefix + DemoBankStatement.EntryReference, StringComparison.Ordinal))
                .GroupBy(l => l.EntryId!.Value).ToDictionary(g => g.Key, g => g.Min(l => l.ImportedAt).UtcDateTime);
            var matchedIds = matched.Keys.ToList();
            var created = await context.AccountingEntries.Where(e => matchedIds.Contains(e.Id)).Select(e => new { e.Id, e.Metadata.Created }).ToListAsync(cancellationToken);
            booked.AddRange(created.Where(e => e.Created >= matched[e.Id]).Select(e => e.Id));

            var lineIds = sampleLines.ConvertAll(l => l.Id);
            var importIds = sampleLines.Select(l => l.ImportId).Distinct().ToList();
            await context.BankTransactions.Where(t => lineIds.Contains(t.Id)).ExecuteDeleteAsync(cancellationToken);
            await context.BankStatementImports
                .Where(i => i.ClubId == clubId && (importIds.Contains(i.Id) || i.FileName == sample.FileName) && !context.BankTransactions.Any(t => t.ImportId == i.Id))
                .ExecuteDeleteAsync(cancellationToken);

            // Also other invoices and suggestions whose money a visitor matched with a line of the sample
            await context.Invoices.Where(i => i.ClubId == clubId && (invoiceIds.Contains(i.Id) || (i.EntryId != null && booked.Contains(i.EntryId.Value)))).ExecuteUpdateAsync(s => s
                .SetProperty(i => i.Status, InvoiceStatus.Issued)
                .SetProperty(i => i.EntryId, (int?)null)
                .SetProperty(i => i.PaidDate, (DateOnly?)null)
                .SetProperty(i => i.CancelledAt, (DateTimeOffset?)null)
                .SetProperty(i => i.CancelReason, (string?)null), cancellationToken);
            await context.AccountingProposals.Where(p => p.ClubId == clubId && (feeKeys.Contains(p.SourceKey) || (p.EntryId != null && booked.Contains(p.EntryId.Value)))).ExecuteUpdateAsync(s => s
                .SetProperty(p => p.Status, AccountingProposalStatus.Open)
                .SetProperty(p => p.EntryId, (int?)null), cancellationToken);

            if (booked.Count > 0)
                await DeleteEntries(booked, cancellationToken);
            await RestoreRules(clubId, sample, cancellationToken);
        }

        private async Task DeleteEntries(List<int> entryIds, CancellationToken cancellationToken)
        {
            var yearIds = await context.AccountingEntries.Where(e => entryIds.Contains(e.Id)).Select(e => e.FiscalYearId).Distinct().ToListAsync(cancellationToken);
            await context.BankTransactions.Where(t => t.EntryId != null && entryIds.Contains(t.EntryId.Value)).ExecuteUpdateAsync(s => s
                .SetProperty(t => t.Status, BankTransactionStatus.Open)
                .SetProperty(t => t.EntryId, (int?)null), cancellationToken);
            // A visitor may have booked the sample receipt of a member and matched a bank line to it: that receipt waits again, with its files
            await context.ExpenseClaims.Where(c => c.EntryId != null && entryIds.Contains(c.EntryId.Value)).ExecuteUpdateAsync(s => s
                .SetProperty(c => c.Status, ExpenseClaimStatus.Approved)
                .SetProperty(c => c.EntryId, (int?)null), cancellationToken);
            await context.AccountingReceipts.Where(r => r.EntryId != null && r.ExpenseClaimId != null && entryIds.Contains(r.EntryId.Value)).ExecuteUpdateAsync(s => s
                .SetProperty(r => r.EntryId, (int?)null), cancellationToken);
            await context.AccountingReceipts.Where(r => r.EntryId != null && entryIds.Contains(r.EntryId.Value)).ExecuteDeleteAsync(cancellationToken);
            await context.AccountingEntries.Where(e => entryIds.Contains(e.Id)).ExecuteDeleteAsync(cancellationToken);

            foreach (var year in await context.FiscalYears.Where(y => yearIds.Contains(y.Id)).OrderBy(y => y.StartDate).ToListAsync(cancellationToken))
            {
                await AccountingBalances.CarryForward(context, year, cancellationToken);
                await context.SaveChangesAsync(cancellationToken);
            }
        }

        private async Task RestoreRules(int clubId, DemoBankSample sample, CancellationToken cancellationToken)
        {
            var rules = await context.BankRules.Where(r => r.ClubId == clubId).Select(r => r.MatchText).ToListAsync(cancellationToken);
            foreach (var line in sample.Lines.Where(l => l.RuleMatch is not null && !rules.Contains(l.RuleMatch)))
            {
                var category = await context.AccountingCategories.Where(c => c.ClubId == clubId && c.Number == line.RuleCategory && !c.IsArchived)
                    .Select(c => (int?)c.Id).FirstOrDefaultAsync(cancellationToken);
                if (category is { } categoryId)
                    context.Add(DemoBankStatement.RuleFor(clubId, line, categoryId));
            }

            await context.SaveChangesAsync(cancellationToken);
        }
    }
}

/// <summary>What the seeder and the sample statement share.</summary>
public static class DemoBankStatement
{
    /// <summary>The days the statement goes back: long enough for each monthly entry of the books.</summary>
    public const int Days = 30;

    /// <summary>The bank's id of every line of the sample starts with it.</summary>
    public const string ReferencePrefix = "CLUBNETZ-DEMO-";

    /// <summary>After the prefix: the line of an entry that was in the books already.</summary>
    public const string EntryReference = "E";

    /// <summary>The day <paramref name="daysAgo"/> before the seed, but not before the fiscal year (in January).</summary>
    public static DateOnly DayOf(DateOnly seededOn, int daysAgo, DateOnly yearStart)
        => seededOn.AddDays(-daysAgo) is var day && day > yearStart ? day : yearStart;

    public static BankRule RuleFor(int clubId, DemoBankLine line, int categoryId)
        => new(clubId, new BankRule.RuleData(line.RuleMatch, null, line.AmountCents < 0 ? BankRuleDirection.Outgoing : BankRuleDirection.Incoming, categoryId, null, line.RuleText, null));

    public static byte[] ToCamt(BankStatement statement, string? accountNumber, string owner, string currency, DateOnly from)
    {
        XNamespace ns = "urn:iso:std:iso:20022:tech:xsd:camt.053.001.08";
        var closingDate = statement.ClosingDate!.Value;
        var id = closingDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        var code = currency.ToUpperInvariant();
        var account = statement.Iban is { } iban
            ? new XElement(ns + "Id", new XElement(ns + "IBAN", iban))
            : new XElement(ns + "Id", new XElement(ns + "Othr", new XElement(ns + "Id", accountNumber ?? "-")));

        var document = new XDocument(new XElement(ns + "Document", new XElement(ns + "BkToCstmrStmt",
            new XElement(ns + "GrpHdr", new XElement(ns + "MsgId", "CLUBNETZ-DEMO"), new XElement(ns + "CreDtTm", $"{id}T20:00:00")),
            new XElement(ns + "Stmt",
                new XElement(ns + "Id", id),
                new XElement(ns + "CreDtTm", $"{id}T20:00:00"),
                new XElement(ns + "Acct", account, new XElement(ns + "Ccy", code), new XElement(ns + "Ownr", new XElement(ns + "Nm", owner))),
                Balance("OPBD", statement.OpeningBalanceCents!.Value, from),
                Balance("CLBD", statement.ClosingBalanceCents!.Value, closingDate),
                statement.Lines.Select(Entry)))));

        using var stream = new MemoryStream();
        using (var writer = XmlWriter.Create(stream, new XmlWriterSettings { Encoding = new UTF8Encoding(false), Indent = true }))
            document.Save(writer);
        return stream.ToArray();

        XElement Balance(string type, long cents, DateOnly date) => new(ns + "Bal",
            new XElement(ns + "Tp", new XElement(ns + "CdOrPrtry", new XElement(ns + "Cd", type))), Amount(cents), Indicator(cents), Day("Dt", date));

        XElement Entry(BankStatementLine line)
        {
            var party = line.AmountCents > 0 ? "Dbtr" : "Cdtr";
            return new XElement(ns + "Ntry",
                Amount(line.AmountCents),
                Indicator(line.AmountCents),
                new XElement(ns + "Sts", new XElement(ns + "Cd", "BOOK")),
                Day("BookgDt", line.BookingDate),
                Day("ValDt", line.BookingDate),
                new XElement(ns + "AcctSvcrRef", line.BankReference),
                new XElement(ns + "NtryDtls", new XElement(ns + "TxDtls",
                    line.CounterpartyName is { } name ? new XElement(ns + "RltdPties", new XElement(ns + party, new XElement(ns + "Pty", new XElement(ns + "Nm", name)))) : null,
                    new XElement(ns + "RmtInf", new XElement(ns + "Ustrd", line.Reference)))));
        }

        XElement Amount(long cents) => new(ns + "Amt", new XAttribute("Ccy", code), (Math.Abs(cents) / 100m).ToString("0.00", CultureInfo.InvariantCulture));
        XElement Indicator(long cents) => new(ns + "CdtDbtInd", cents >= 0 ? "CRDT" : "DBIT");
        XElement Day(string name, DateOnly date) => new(ns + name, new XElement(ns + "Dt", date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)));
    }
}

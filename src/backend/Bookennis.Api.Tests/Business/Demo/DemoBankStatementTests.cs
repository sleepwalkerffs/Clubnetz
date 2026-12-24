using System.Globalization;
using System.Text;
using Bookennis.Api.Business.Accounting;
using Bookennis.Api.Business.Demo;
using Bookennis.Api.Config;
using Bookennis.Api.Data;
using Bookennis.Api.Business.Payments.Stripe;
using Bookennis.Domain.Accounting;
using Bookennis.Domain.Clubs;
using Bookennis.Shared.Controller.Accounting;
using FluentAssertions;
using Fusonic.Extensions.Common.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using Xunit;
using AccountingProposalStatus = Bookennis.Domain.Accounting.AccountingProposalStatus;
using BankTransactionStatus = Bookennis.Domain.Accounting.BankTransactionStatus;
using InvoiceStatus = Bookennis.Domain.Accounting.InvoiceStatus;

namespace Bookennis.Api.Tests.Business.Demo;

/// <summary>The sample bank statement of the demo: every line leads somewhere, the books fit at the end, and the next visitor starts anew.</summary>
public class DemoBankStatementTests(TestFixture fixture) : TestBase(fixture)
{
    private static readonly AppSettings DemoSettings = new() { Demo = new DemoSettings { Enabled = true } };

    private AppDbContext CreateContext() => DemoReset.CreateContext(Query(ctx => ctx.Database.GetConnectionString())!);

    [Theory]
    [InlineData("Europe", "2026-12-21T03:00:00Z")]
    [InlineData("UnitedStates", "2026-12-21T03:00:00Z")]
    [InlineData("Europe", "2027-01-02T03:00:00Z")] // the books of the year have hardly started
    [InlineData("UnitedStates", "2027-01-01T03:00:00Z")] // still the last evening of the year before there
    [InlineData("Europe", "2027-07-05T19:00:00Z")]
    [InlineData("UnitedStates", "2027-03-01T10:00:00Z")]
    public async Task Import_LeadsEveryLineSomewhere_FitsTheBooks_AndStartsAnewForTheNextVisitor(string clubKey, string nowText)
    {
        var now = DateTimeOffset.Parse(nowText, CultureInfo.InvariantCulture);
        await using (var context = CreateContext())
            await new DemoSeeder(context, now).Seed(CancellationToken.None);
        var content = clubKey == "Europe" ? DemoContent.Europe : DemoContent.UnitedStates;
        var sample = content.BankSample;
        var (clubId, userId) = await Visitor(content);
        var before = await Books(clubId);
        before.OpenInvoices.Should().Be(sample.Invoices.Length);
        before.OpenProposals.Should().Be(sample.FeeDaysAgo.Length);

        // The hourly job finds every paid membership in the books or among the suggestions
        await using (var context = CreateContext())
        {
            var sync = await new SyncAccountingProposals.Handler(context, Substitute.For<IStripeGateway>(), NullLogger<SyncAccountingProposals>.Instance)
                .Handle(new SyncAccountingProposals(clubId, now.AddHours(1)), CancellationToken.None);
            sync.Created.Should().Be(0);
        }

        var file = await Create(clubId);
        var result = await Import(clubId, userId, file);
        result.Skipped.Should().Be(0);

        // Each kind of line is there, and only the two without a rule are left to the visitor
        var lines = await OpenLines(clubId);
        lines.Should().HaveCount(result.Imported);
        lines.Count(l => l.Matches.Any(m => m.Kind == BankMatchKind.Invoice)).Should().Be(sample.Invoices.Count(i => i.PaidDaysAgo is not null));
        lines.Count(l => l.Matches.Any(m => m.Kind == BankMatchKind.Proposal)).Should().Be(sample.FeeDaysAgo.Length);
        lines.Count(l => l.RuleId is not null && l.Matches.Count == 0).Should().Be(sample.Lines.Count(l => l.RuleMatch is not null));
        lines.Where(l => l.RuleId is null && l.Matches.Count == 0).Select(l => l.CounterpartyName).Should()
            .BeEquivalentTo(sample.Lines.Where(l => l.RuleMatch is null).Select(l => l.Counterparty));

        await BookEverything(clubId, userId, sample);
        (await OpenLines(clubId)).Should().BeEmpty();
        await using (var context = CreateContext())
        {
            var import = (await new GetBankStatementImports.Handler(context).Handle(new GetBankStatementImports(clubId, null), CancellationToken.None)).Should().ContainSingle().Which;
            import.ClosingBalanceCents.Should().NotBeNull().And.Be(import.BooksBalanceCents, "every line is booked");
        }

        // The next visitor: the same statement again, nothing of the one before is left
        var second = await Create(clubId);
        Encoding.UTF8.GetString(second.Data).Should().Be(Encoding.UTF8.GetString(file.Data));
        (await Books(clubId)).Should().Be(before);
        (await Import(clubId, userId, second)).Imported.Should().Be(result.Imported);
        (await OpenLines(clubId)).Should().HaveCount(result.Imported);
    }

    [Fact]
    public async Task Create_KeepsWhatAVisitorBookedWithoutTheSample_AndRestoresItsRules()
    {
        await using (var context = CreateContext())
            await new DemoSeeder(context, DateTimeOffset.UtcNow).Seed(CancellationToken.None);
        var sample = DemoContent.Europe.BankSample;
        var (clubId, userId) = await Visitor(DemoContent.Europe);
        await Import(clubId, userId, await Create(clubId));

        // Somebody writes an invoice with the amount of a line, matches it, and deletes the rules
        var donation = (await OpenLines(clubId)).Single(l => l.CounterpartyName == sample.Lines[3].Counterparty);
        int invoiceId;
        await using (var context = CreateContext())
        {
            var settings = await context.InvoiceSettings.SingleAsync(s => s.ClubId == clubId);
            var category = await context.AccountingCategories.SingleAsync(c => c.ClubId == clubId && c.Number == "4400");
            var invoice = new Invoice(clubId, new Invoice.InvoiceData(null, "Visitor", null, null, "Visitor", null, null, donation.BookingDate, donation.BookingDate,
                [new Invoice.LineData("X", 1, donation.AmountCents, category.Id, null)]), true);
            invoice.Issue(settings, 99, DateTimeOffset.UtcNow);
            context.Add(invoice);
            context.RemoveRange(await context.BankRules.Where(r => r.ClubId == clubId).ToListAsync());
            await context.SaveChangesAsync();
            invoiceId = invoice.Id;
        }

        await Match(clubId, userId, donation.Id, new MatchBankTransactionModel { InvoiceId = invoiceId });

        await Create(clubId);

        await using var check = CreateContext();
        (await check.Invoices.SingleAsync(i => i.Id == invoiceId)).Status.Should().Be(InvoiceStatus.Issued, "its money is on the sample, which starts anew");
        (await check.BankRules.CountAsync(r => r.ClubId == clubId)).Should().Be(sample.Lines.Count(l => l.RuleMatch is not null));
        (await check.BankTransactions.AnyAsync(t => t.ClubId == clubId)).Should().BeFalse();
        (await check.BankStatementImports.AnyAsync(i => i.ClubId == clubId)).Should().BeFalse();
    }

    [Fact]
    public async Task Create_PutsABookedReceiptOfAMemberBack_WhenItsEntryWasMatchedWithTheSample()
    {
        await using (var context = CreateContext())
            await new DemoSeeder(context, DateTimeOffset.UtcNow).Seed(CancellationToken.None);
        var (clubId, userId) = await Visitor(DemoContent.Europe);
        await Import(clubId, userId, await Create(clubId));

        // A visitor books the receipt the member sent with the amount of a line and matches the line with it
        var line = (await OpenLines(clubId)).First(l => l.AmountCents < 0);
        int claimId, entryId;
        await using (var context = CreateContext())
        {
            var claim = await context.ExpenseClaims.SingleAsync(c => c.ClubId == clubId);
            var category = await context.AccountingCategories.FirstAsync(c => c.ClubId == clubId && c.Kind == Bookennis.Domain.Accounting.AccountingCategoryKind.Expense);
            var entry = await new BookExpenseClaim.Handler(context, Substitute.For<IExpenseClaimPushNotifier>()).Handle(new BookExpenseClaim(clubId, userId, claim.Id, new SaveAccountingEntryModel
            {
                Date = line.BookingDate, Text = "Visitor", Kind = Bookennis.Shared.Controller.Accounting.AccountingEntryKind.Booking, MoneyAccountId = line.MoneyAccountId,
                Lines = [new SaveAccountingEntryLineModel { CategoryId = category.Id, AmountCents = -line.AmountCents }],
            }, claim.SubmittedAt, DateTimeOffset.UtcNow), CancellationToken.None);
            (claimId, entryId) = (claim.Id, entry.Id);
        }
        await Match(clubId, userId, line.Id, new MatchBankTransactionModel { EntryId = entryId });

        await Create(clubId);

        await using var check = CreateContext();
        (await check.AccountingEntries.AnyAsync(e => e.Id == entryId)).Should().BeFalse("it was booked from the sample");
        var back = await check.ExpenseClaims.SingleAsync(c => c.Id == claimId);
        back.Should().BeEquivalentTo(new { Status = Bookennis.Domain.Accounting.ExpenseClaimStatus.Approved, EntryId = (int?)null }, o => o.ExcludingMissingMembers());
        (await check.AccountingReceipts.CountAsync(r => r.ExpenseClaimId == claimId && r.EntryId == null)).Should().Be(1, "its file stays with it");
    }

    [Fact]
    public async Task Create_OutsideTheDemo_IsNotFound()
    {
        await using var context = CreateContext();

        var act = () => new CreateDemoBankStatement.Handler(context, new AppSettings()).Handle(new CreateDemoBankStatement(TestDataSeed.ClubId), CancellationToken.None);

        await act.Should().ThrowAsync<EntityNotFoundException>();
    }

    private async Task<(int ClubId, int UserId)> Visitor(DemoClubContent content)
    {
        await using var context = CreateContext();
        var clubId = await context.Clubs.Where(c => c.Name == content.Name).Select(c => c.Id).SingleAsync();
        var email = content.Personas.Single(p => p.Persona == DemoPersona.Treasurer).Email;
        return (clubId, await context.Users.Where(u => u.Email == email).Select(u => u.Id).SingleAsync());
    }

    private async Task<DemoBankStatementFile> Create(int clubId)
    {
        await using var context = CreateContext();
        await using var transaction = await context.Database.BeginTransactionAsync();
        var file = await new CreateDemoBankStatement.Handler(context, DemoSettings).Handle(new CreateDemoBankStatement(clubId), CancellationToken.None);
        await transaction.CommitAsync();
        return file;
    }

    private async Task<BankImportResultDto> Import(int clubId, int userId, DemoBankStatementFile file)
    {
        await using var context = CreateContext();
        return await new ImportBankStatement.Handler(context)
            .Handle(new ImportBankStatement(clubId, userId, file.MoneyAccountId, file.FileName, file.Data, null, DateTimeOffset.UtcNow), CancellationToken.None);
    }

    private async Task<List<BankTransactionDto>> OpenLines(int clubId)
    {
        await using var context = CreateContext();
        return (await new GetBankTransactions.Handler(context).Handle(new GetBankTransactions(clubId, null, BankTransactionStatus.Open), CancellationToken.None)).Transactions;
    }

    private async Task Match(int clubId, int userId, int lineId, MatchBankTransactionModel model)
    {
        await using var context = CreateContext();
        await new MatchBankTransaction.Handler(context).Handle(new MatchBankTransaction(clubId, userId, lineId, model, DateTimeOffset.UtcNow), CancellationToken.None);
    }

    private async Task BookEverything(int clubId, int userId, DemoBankSample sample)
    {
        await using (var context = CreateContext())
        {
            var booked = await new BookBankTransactionsByRules.Handler(context).Handle(new BookBankTransactionsByRules(clubId, userId, null, DateTimeOffset.UtcNow), CancellationToken.None);
            booked.Booked.Should().Be(sample.Lines.Count(l => l.RuleMatch is not null));
        }

        // One after the other as a visitor clicks: a match may be gone after the click before
        while ((await OpenLines(clubId)).FirstOrDefault(l => l.Matches.Count > 0) is { } line)
        {
            var match = line.Matches[0];
            await Match(clubId, userId, line.Id, match.Kind switch
            {
                BankMatchKind.Entry => new MatchBankTransactionModel { EntryId = match.Id },
                BankMatchKind.Invoice => new MatchBankTransactionModel { InvoiceId = match.Id },
                _ => new MatchBankTransactionModel { ProposalId = match.Id },
            });
        }

        foreach (var line in await OpenLines(clubId))
        {
            await using var context = CreateContext();
            var income = line.AmountCents > 0;
            var category = await context.AccountingCategories.FirstAsync(c => c.ClubId == clubId && c.Kind == (income ? Bookennis.Domain.Accounting.AccountingCategoryKind.Income : Bookennis.Domain.Accounting.AccountingCategoryKind.Expense));
            await new BookBankTransaction.Handler(context).Handle(new BookBankTransaction(clubId, userId, line.Id, new SaveAccountingEntryModel
            {
                Date = line.BookingDate, Text = "Visitor", Kind = Bookennis.Shared.Controller.Accounting.AccountingEntryKind.Booking, MoneyAccountId = line.MoneyAccountId,
                Lines = [new SaveAccountingEntryLineModel { CategoryId = category.Id, AmountCents = Math.Abs(line.AmountCents) }],
            }, DateTimeOffset.UtcNow), CancellationToken.None);
        }
    }

    private async Task<(int Entries, long Lines, int Receipts, int OpenInvoices, int OpenProposals, int BankLines)> Books(int clubId)
    {
        await using var context = CreateContext();
        var entryIds = context.AccountingEntries.Where(e => e.ClubId == clubId).Select(e => e.Id);
        return (await entryIds.CountAsync(),
            await context.AccountingEntryLines.Where(l => entryIds.Contains(l.AccountingEntryId)).SumAsync(l => (long)l.AmountCents),
            await context.AccountingReceipts.CountAsync(r => r.ClubId == clubId),
            await context.Invoices.CountAsync(i => i.ClubId == clubId && i.Status == InvoiceStatus.Issued && i.EntryId == null),
            await context.AccountingProposals.CountAsync(p => p.ClubId == clubId && p.Status == AccountingProposalStatus.Open),
            await context.BankTransactions.CountAsync(t => t.ClubId == clubId));
    }
}

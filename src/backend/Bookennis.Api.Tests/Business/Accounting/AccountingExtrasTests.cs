using System.IO.Compression;
using System.Text;
using Bookennis.Api.Business.Accounting;
using Bookennis.Api.Tests.Business.ClubAnnouncements;
using Bookennis.Domain.Accounting;
using Bookennis.Domain.Exceptions;
using Bookennis.Domain.User;
using Bookennis.Shared.Controller.Accounting;
using FluentAssertions;
using Fusonic.Extensions.Common.Entities;
using Microsoft.EntityFrameworkCore;
using NSubstitute;
using SkiaSharp;
using Xunit;
using AccountingCategoryKind = Bookennis.Shared.Controller.Accounting.AccountingCategoryKind;
using AccountingEntryKind = Bookennis.Shared.Controller.Accounting.AccountingEntryKind;
using MoneyAccountKind = Bookennis.Shared.Controller.Accounting.MoneyAccountKind;
using TaxLimitKind = Bookennis.Shared.Controller.Accounting.TaxLimitKind;
using TaxLimitMeasure = Bookennis.Shared.Controller.Accounting.TaxLimitMeasure;
using TaxLimitPeriod = Bookennis.Shared.Controller.Accounting.TaxLimitPeriod;
using TaxLimitState = Bookennis.Shared.Controller.Accounting.TaxLimitState;
using TaxSphere = Bookennis.Shared.Controller.Accounting.TaxSphere;

namespace Bookennis.Api.Tests.Business.Accounting;

/// <summary>Tax limits, the budget, VAT, reading receipts, the exports for the tax adviser and donations.</summary>
public class AccountingExtrasTests(TestFixture fixture) : TestBase(fixture)
{
    private const int ClubId = TestDataSeed.ClubId;
    private const int TreasurerUserId = TestDataSeed.AdminId;
    private static readonly DateTimeOffset Now = new(2026, 11, 6, 10, 0, 0, TimeSpan.Zero);

    private async Task<AccountingDto> SetUp(Country? country = null, int startMonth = 1, int firstYear = 2026)
    {
        if (country is not null)
        {
            await QueryAsync(async ctx =>
            {
                (await ctx.Clubs.SingleAsync(c => c.Id == ClubId)).SetRegion(country.Value, country == Country.Germany ? "Europe/Berlin" : "Europe/Vienna", "eur");
                await ctx.SaveChangesAsync();
                return 0;
            });
        }
        await SendAsync(new SetUpAccounting(ClubId, new SetUpAccountingModel { FiscalYearStartMonth = startMonth, FirstYear = firstYear }, Now));
        return await Basics();
    }

    private Task<AccountingDto> Basics() => SendAsync(new GetAccounting(ClubId, TreasurerUserId, true, false));

    private static int Account(AccountingDto basics, MoneyAccountKind kind = MoneyAccountKind.Bank) => basics.MoneyAccounts.First(a => a.Kind == kind).Id;

    private static AccountingCategoryDto Category(AccountingDto basics, string number) => basics.Categories.Single(c => c.Number == number);

    private Task<AccountingEntryDetailDto> Book(AccountingDto basics, string category, int amountCents, DateOnly? date = null, int? vat = null, int? costCenterId = null, int? memberId = null,
        string text = "Entry", string? name = null, List<int>? receiptIds = null)
        => SendAsync(new CreateAccountingEntry(ClubId, TreasurerUserId, new SaveAccountingEntryModel
        {
            Date = date ?? new DateOnly(2026, 3, 1),
            Text = text,
            Kind = AccountingEntryKind.Booking,
            MoneyAccountId = Account(basics),
            Lines = [new SaveAccountingEntryLineModel { CategoryId = Category(basics, category).Id, AmountCents = amountCents, VatRateBp = vat, CostCenterId = costCenterId }],
            CounterpartyMemberId = memberId,
            CounterpartyName = name,
            ReceiptIds = receiptIds ?? [],
        }, Now));

    private static async Task<PreconditionException> Rejected(Func<Task> act, AccountingErrorCode code)
    {
        var error = (await act.Should().ThrowAsync<PreconditionException>()).Which;
        error.ErrorCode.Should().Be(code.ToString());
        return error;
    }

    // ---------- tax limits ----------

    private async Task<Dictionary<TaxLimitKind, TaxLimitDto>> Limits(AccountingDto basics, int year = 0)
        => (await SendAsync(new GetTaxLimits(ClubId, basics.FiscalYears.OrderBy(y => y.StartDate).ElementAt(year).Id, Now))).Limits.ToDictionary(l => l.Kind);

    [Fact]
    public async Task TaxLimits_OfAustria_CountTheCategoriesOfTheirSphere()
    {
        var basics = await SetUp();
        await Book(basics, "4300", 26_000_00);
        await Book(basics, "4400", 80_000_00);
        await Book(basics, "5600", 5_000_00);
        await Book(basics, "4000", 500_000_00);
        var cancelled = await Book(basics, "4300", 90_000_00);
        await SendAsync(new CancelAccountingEntry(ClubId, TreasurerUserId, cancelled.Id, "Typo", Now));

        var limits = await Limits(basics);

        limits.Should().HaveCount(7);
        limits[TaxLimitKind.AustriaHarmfulTurnover].Should().BeEquivalentTo(new { Value = 106_000_00L, State = TaxLimitState.Reached, PeriodLabel = "2026" }, o => o.ExcludingMissingMembers());
        limits[TaxLimitKind.AustriaCanteenTurnover].Should().BeEquivalentTo(new { Value = 26_000_00L, State = TaxLimitState.Near }, o => o.ExcludingMissingMembers());
        limits[TaxLimitKind.AustriaProfit].Value.Should().Be(101_000_00);
        limits[TaxLimitKind.AustriaDoubleEntry].Should().BeEquivalentTo(new { Value = 606_000_00L, PreviousValue = (long?)0L, State = TaxLimitState.Ok }, o => o.ExcludingMissingMembers());
    }

    [Fact]
    public async Task TaxLimits_ByCalendarYear_CountBothFiscalYearsInIt()
    {
        var basics = await SetUp(startMonth: 10, firstYear: 2025);
        await SendAsync(new CreateFiscalYear(ClubId, Now));
        basics = await Basics();
        await Book(basics, "4300", 1_00, new DateOnly(2025, 12, 31));
        await Book(basics, "4300", 10_00, new DateOnly(2026, 2, 1));
        await Book(basics, "4300", 100_00, new DateOnly(2026, 10, 2));

        // Today is in November 2026, in the second fiscal year; the first one ended in the calendar year 2026 too
        foreach (var year in new[] { 0, 1 })
        {
            var limits = await Limits(basics, year);
            limits[TaxLimitKind.AustriaCanteenTurnover].Should().BeEquivalentTo(new { Value = 110_00L, PeriodLabel = "2026" }, o => o.ExcludingMissingMembers());
            limits[TaxLimitKind.AustriaProfit].Value.Should().Be(year == 0 ? 11_00 : 100_00, "the profit follows the fiscal year");
        }
    }

    [Fact]
    public async Task TaxLimits_AreChangedPerClub_AndResetToTheCountry()
    {
        var basics = await SetUp();
        await SendAsync(new SetTaxLimitValue(ClubId, new SetTaxLimitValueModel { Key = "AustriaCanteenDays", Year = 2026, Value = 45 }));
        await Rejected(() => SendAsync(new SetTaxLimitValue(ClubId, new SetTaxLimitValueModel { Key = "AustriaProfit", Year = 2026, Value = 45 })), AccountingErrorCode.AccountingTaxLimitInvalid);
        var before = await SendAsync(new GetTaxLimits(ClubId, basics.FiscalYears.Single().Id, Now));
        before.IsCustomized.Should().BeFalse();
        before.Limits.Single(l => l.Kind == TaxLimitKind.AustriaCanteenDays).Should().BeEquivalentTo(new { Value = 45L, State = TaxLimitState.Near }, o => o.ExcludingMissingMembers());

        var own = new TaxLimitModel { Name = "Sponsoring", Limit = 1_000_00, Measure = TaxLimitMeasure.Income, Period = TaxLimitPeriod.FiscalYear, CategoryIds = [Category(basics, "4400").Id, 99] };
        await SendAsync(new SaveTaxLimits(ClubId, new SaveTaxLimitsModel { Limits = [.. before.Limits.Select(l => l.Kind == TaxLimitKind.AustriaProfit ? l with { Limit = 15_000_00, IsActive = false } : l), own] }));
        await Book(basics, "4400", 2_000_00);

        var after = await SendAsync(new GetTaxLimits(ClubId, basics.FiscalYears.Single().Id, Now));
        after.IsCustomized.Should().BeTrue();
        after.Limits.Single(l => l.Kind == TaxLimitKind.AustriaProfit).Should().BeEquivalentTo(new { Limit = 15_000_00L, IsActive = false }, o => o.ExcludingMissingMembers());
        after.Limits.Single(l => l.Kind == TaxLimitKind.AustriaCanteenDays).Value.Should().Be(45, "the number belongs to the limit");
        var added = after.Limits.Single(l => l.Kind == TaxLimitKind.Custom);
        added.Should().BeEquivalentTo(new { Name = "Sponsoring", Value = 2_000_00L, State = TaxLimitState.Reached }, o => o.ExcludingMissingMembers());
        added.Key.Should().NotBeEmpty();
        added.CategoryIds.Should().Equal(Category(basics, "4400").Id);

        await SendAsync(new SaveTaxLimits(ClubId, new SaveTaxLimitsModel()));
        (await SendAsync(new GetTaxLimits(ClubId, basics.FiscalYears.Single().Id, Now))).IsCustomized.Should().BeFalse();
    }

    [Fact]
    public async Task CanteenHint_ShowsOldCanteenCategories_UntilDismissed()
    {
        var basics = await SetUp();
        async Task<List<int>> Hint() => (await SendAsync(new GetTaxLimits(ClubId, basics.FiscalYears.Single().Id, Now))).CanteenHintCategoryIds;
        (await Hint()).Should().BeEmpty("the template has the right sphere");

        var canteen = Category(basics, "4300");
        await SendAsync(new UpdateAccountingCategory(ClubId, canteen.Id, new SaveAccountingCategoryModel { Kind = AccountingCategoryKind.Income, Name = canteen.Name, Number = canteen.Number, TaxSphere = TaxSphere.AuxiliaryOperation }));
        (await Hint()).Should().Equal(canteen.Id);

        await SendAsync(new DismissCanteenHint(ClubId));
        (await Hint()).Should().BeEmpty();
    }

    // ---------- budget ----------

    [Fact]
    public async Task Budget_ComparesPlannedAndActual_WithTheRestOfACategory()
    {
        var basics = await SetUp();
        var year = basics.FiscalYears.Single().Id;
        var youth = await SendAsync(new CreateCostCenter(ClubId, new SaveCostCenterModel { Name = "Youth" }));
        var other = await SendAsync(new CreateCostCenter(ClubId, new SaveCostCenterModel { Name = "Other" }));
        await Book(basics, "5110", 100_00, costCenterId: youth.Id);
        await Book(basics, "5110", 30_00, costCenterId: other.Id);
        await Book(basics, "5110", 5_00);
        await Book(basics, "4000", 900_00);
        var balls = Category(basics, "5110").Id;
        SaveBudgetLineModel Line(int categoryId, int amount, int? costCenterId = null) => new() { CategoryId = categoryId, AmountCents = amount, CostCenterId = costCenterId };

        var budget = await SendAsync(new SaveBudget(ClubId, year, new SaveBudgetModel { Lines = [Line(balls, 80_00, youth.Id), Line(balls, 50_00), Line(Category(basics, "4000").Id, 1_000_00), Line(Category(basics, "4010").Id, 0)] }));

        budget.Should().BeEquivalentTo(new { HasBudget = true, BudgetIncomeCents = 1_000_00L, BudgetExpenseCents = 130_00L, ActualIncomeCents = 900_00L, ActualExpenseCents = 135_00L, PreviousIncomeCents = (long?)null },
            o => o.ExcludingMissingMembers());
        budget.Categories.Should().HaveCount(2);
        budget.Categories.Single(c => c.CategoryId == balls).Lines.Select(l => (l.CostCenterId, l.BudgetCents, l.ActualCents))
            .Should().Equal((youth.Id, 80_00, 100_00), (null, 50_00, 35_00));

        await Rejected(() => SendAsync(new SaveBudget(ClubId, year, new SaveBudgetModel { Lines = [Line(balls, 1), Line(balls, 2)] })), AccountingErrorCode.AccountingBudgetInvalid);
        await FluentActions.Awaiting(() => SendAsync(new SaveBudget(ClubId, year, new SaveBudgetModel { Lines = [Line(1, 1)] }))).Should().ThrowAsync<EntityNotFoundException>();
        await Rejected(() => SendAsync(new DeleteCostCenter(ClubId, youth.Id)), AccountingErrorCode.AccountingInUse);
        Encoding.ASCII.GetString((await SendAsync(new GetBudgetPdf(ClubId, year))).Data, 0, 5).Should().Be("%PDF-");

        (await SendAsync(new SaveBudget(ClubId, year, new SaveBudgetModel()))).HasBudget.Should().BeFalse();
        await SendAsync(new CloseFiscalYear(ClubId, TreasurerUserId, year, Now));
        await Rejected(() => SendAsync(new SaveBudget(ClubId, year, new SaveBudgetModel { Lines = [Line(balls, 1)] })), AccountingErrorCode.AccountingFiscalYearClosed);
    }

    // ---------- VAT ----------

    private Task<AccountingOptionsDto> Options(bool vat = false, bool reads = false, int? consultant = null, int? client = null)
        => SendAsync(new SaveAccountingOptions(ClubId, new SaveAccountingOptionsModel { ChargesVat = vat, ReadsReceipts = reads, DatevConsultantNumber = consultant, DatevClientNumber = client }));

    [Fact]
    public async Task VatReport_SumsByRate_AndSaysWhatIsMissing()
    {
        var basics = await SetUp();
        await Options(vat: true);
        await Book(basics, "4400", 120_00, vat: 2000);
        await Book(basics, "4300", 110_00, vat: 1000);
        await Book(basics, "4000", 50_00);
        await Book(basics, "5600", 60_00, vat: 2000);
        await Book(basics, "4400", 999_00, new DateOnly(2026, 4, 1), vat: 2000);
        await Rejected(() => Book(basics, "4400", 1, vat: 9000), AccountingErrorCode.AccountingVatRateInvalid);

        var report = await SendAsync(new GetVatReport(ClubId, new DateOnly(2026, 1, 1), new DateOnly(2026, 3, 31)));

        report.Should().BeEquivalentTo(new { OutputVatCents = 30_00L, InputVatCents = 10_00L, PayableCents = 20_00L, LinesWithoutRate = 1 }, o => o.ExcludingMissingMembers());
        report.Rows.Select(r => (r.Kind, r.RateBp, r.GrossCents, r.NetCents, r.VatCents)).Should().Equal(
            (AccountingCategoryKind.Income, 2000, 120_00, 100_00, 20_00), (AccountingCategoryKind.Income, 1000, 110_00, 100_00, 10_00),
            (AccountingCategoryKind.Income, null, 50_00, 50_00, 0), (AccountingCategoryKind.Expense, 2000, 60_00, 50_00, 10_00));
    }

    [Fact]
    public async Task VatReport_RoundsPerEntry_LikeTheInvoice()
    {
        var basics = await SetUp(Country.Germany);
        await Options(vat: true);
        await SendAsync(new CreateAccountingEntry(ClubId, TreasurerUserId, new SaveAccountingEntryModel
        {
            Date = new DateOnly(2026, 3, 1), Text = "Invoice", Kind = AccountingEntryKind.Booking, MoneyAccountId = Account(basics),
            Lines = [.. new[] { "4400", "4300" }.Select(number => new SaveAccountingEntryLineModel { CategoryId = Category(basics, number).Id, AmountCents = 10_00, VatRateBp = 1900 })],
        }, Now));

        // 20.00 with 19 %: 3.19, not twice 1.60
        (await SendAsync(new GetVatReport(ClubId, new DateOnly(2026, 1, 1), new DateOnly(2026, 12, 31)))).OutputVatCents.Should().Be(3_19);
    }

    [Fact]
    public async Task EntriesTheAppBooks_GetTheRateOfTheCategory_WhenTheClubChargesVat()
    {
        var basics = await SetUp();
        var canteen = Category(basics, "4300");
        await SendAsync(new UpdateAccountingCategory(ClubId, canteen.Id, new SaveAccountingCategoryModel
        {
            Kind = AccountingCategoryKind.Income, Name = canteen.Name, Number = canteen.Number, TaxSphere = canteen.TaxSphere, VatRateBp = 2000,
        }));
        async Task<int?> BookProposal(string key)
        {
            var id = await QueryAsync(async ctx =>
            {
                var proposal = new AccountingProposal(ClubId, Domain.Accounting.AccountingSource.Clubhouse, key,
                    new AccountingProposal.ProposalData(new DateOnly(2026, 5, 1), "Clubhouse", Domain.Accounting.AccountingEntryKind.Booking, Account(basics), null, canteen.Id, 12_00, null, null), Now);
                ctx.Add(proposal);
                await ctx.SaveChangesAsync();
                return proposal.Id;
            });
            var entry = await SendAsync(new BookAccountingProposal(ClubId, TreasurerUserId, id, new BookAccountingProposalModel(), Now));
            return entry.Lines.Single().VatRateBp;
        }

        (await BookProposal("a")).Should().BeNull();
        await Options(vat: true);
        (await BookProposal("b")).Should().Be(2000);
    }

    [Fact]
    public async Task OnlineAccount_MustBeAPaymentProvider()
    {
        var basics = await SetUp();
        await Rejected(() => SendAsync(new UpdateAccountingAutomation(ClubId, new SaveAccountingAutomationModel { OnlineMoneyAccountId = Account(basics) }, Now)),
            AccountingErrorCode.AccountingOnlineAccountNotPaymentProvider);
    }

    // ---------- reading receipts ----------

    /// <summary>The reader is a substitute for the whole class: every test sets it as it needs it.</summary>
    private IReceiptReader Reader(bool available, ReadReceipt? result = null)
    {
        var reader = GetInstance<IReceiptReader>();
        reader.ClearReceivedCalls();
        reader.IsAvailable.Returns(available);
        reader.Read(Arg.Any<ReceiptReadingRequest>(), Arg.Any<CancellationToken>()).Returns(result);
        return reader;
    }

    private Task<AccountingReceiptDto> Upload(string name = "receipt.pdf") => SendAsync(new UploadAccountingReceipt(ClubId, TreasurerUserId, ClubAnnouncementSeed.File(name, "%PDF-1.7 x"u8.ToArray()), Now));

    [Fact]
    public async Task ReadingReceipts_IsOff_UntilTheServerCanAndTheClubWants()
    {
        await SetUp();
        var receipt = await Upload();
        Reader(available: false);
        (await Options(reads: true)).Should().BeEquivalentTo(new { ReadsReceipts = false, CanReadReceipts = false }, o => o.ExcludingMissingMembers());

        var reader = Reader(available: true, new ReadReceipt("2026-11-01", 24.5m, "Shop", null, null, null));
        await Rejected(() => SendAsync(new ReadAccountingReceipt(ClubId, receipt.Id, Now)), AccountingErrorCode.AccountingReceiptReadingOff);
        await reader.DidNotReceiveWithAnyArgs().Read(default!, default);

        (await Options(reads: true)).ReadsReceipts.Should().BeTrue();
        (await SendAsync(new ReadAccountingReceipt(ClubId, receipt.Id, Now))).AmountCents.Should().Be(24_50);
    }

    [Fact]
    public async Task ReadReceipt_OnlyLetsPlausibleValuesThrough()
    {
        var basics = await SetUp();
        var receipt = await Upload();
        var balls = Category(basics, "5110").Id;
        Reader(true, new ReadReceipt("2026-11-01", 24.505m, "  Sport \n Shop ", new string('x', 900), 20m, balls));
        await Options(vat: true, reads: true);

        var good = await SendAsync(new ReadAccountingReceipt(ClubId, receipt.Id, Now));
        good.Should().BeEquivalentTo(new { Date = new DateOnly(2026, 11, 1), AmountCents = 24_51, Supplier = "Sport Shop", VatRateBp = 2000, CategoryId = balls }, o => o.ExcludingMissingMembers());
        good.Text!.Length.Should().Be(AccountingEntry.MaxTextLength);

        // A date years ahead, a negative amount, a rate and an (income) category that can't be
        Reader(true, new ReadReceipt("2062-01-01", -5m, "Shop", "", 200m, Category(basics, "4000").Id));
        (await SendAsync(new ReadAccountingReceipt(ClubId, receipt.Id, Now))).Should().BeEquivalentTo(new ReceiptSuggestionDto { Supplier = "Shop" });

        Reader(true, new ReadReceipt(null, null, null, null, null, null));
        await Rejected(() => SendAsync(new ReadAccountingReceipt(ClubId, receipt.Id, Now)), AccountingErrorCode.AccountingReceiptNotReadable);
        Reader(true);
        await Rejected(() => SendAsync(new ReadAccountingReceipt(ClubId, receipt.Id, Now)), AccountingErrorCode.AccountingReceiptNotReadable);
    }

    [Fact]
    public async Task ReadReceipt_RefusesLargePdfs_BeforeAskingTheModel()
    {
        await SetUp();
        await Options(reads: true);
        var reader = Reader(true, new ReadReceipt("2026-11-01", 24.5m, "Shop", null, null, null));
        var large = new byte[ReadAccountingReceipt.MaxPdfBytes + 1];
        "%PDF-1.7 "u8.CopyTo(large);
        var receipt = await SendAsync(new UploadAccountingReceipt(ClubId, TreasurerUserId, ClubAnnouncementSeed.File("large.pdf", large), Now));

        await Rejected(() => SendAsync(new ReadAccountingReceipt(ClubId, receipt.Id, Now)), AccountingErrorCode.AccountingReceiptTooLarge);
        await reader.DidNotReceiveWithAnyArgs().Read(default!, default);
    }

    [Fact]
    public void ReadingQuota_IsPerClubAndDay()
    {
        var quota = new ReceiptReadingQuota();
        for (var i = 0; i < ReceiptReadingQuota.MaxPerClubAndDay; i++)
            quota.TryTake(1, Now).Should().BeTrue();

        quota.TryTake(1, Now.AddHours(13)).Should().BeFalse();
        quota.TryTake(2, Now).Should().BeTrue("another club has its own");
        quota.TryTake(1, Now.AddDays(1)).Should().BeTrue("a new day starts again");
    }

    [Fact]
    public void Reader_IsNeverAvailableInTheDemo()
    {
        var settings = new Config.AppSettings { ReceiptReading = new Config.ReceiptReadingSettings { Region = "eu-central-1" } };
        new BedrockReceiptReader(settings, Microsoft.Extensions.Logging.Abstractions.NullLogger<BedrockReceiptReader>.Instance).IsAvailable.Should().BeTrue();
        settings.Demo.Enabled = true;
        new BedrockReceiptReader(settings, Microsoft.Extensions.Logging.Abstractions.NullLogger<BedrockReceiptReader>.Instance).IsAvailable.Should().BeFalse();
    }

    [Theory]
    [InlineData("eu.anthropic.claude-haiku-4-5-20251001-v1:0", false)]
    [InlineData("eu.anthropic.claude-sonnet-4-5-20250929-v1:0", false)]
    [InlineData("eu.anthropic.claude-haiku-5-5", true)]
    public void Reader_SendsTheEffort_OnlyToModelsThatKnowIt(string model, bool sent)
    {
        var json = System.Text.Json.JsonSerializer.Serialize(BedrockReceiptReader.OutputFor(model));

        json.Contains("\"effort\"").Should().Be(sent);
        json.Should().Contain("json_schema");
    }

    [Fact]
    public void Reader_StaysInTheEu_ByDefault()
        => new Config.ReceiptReadingSettings().Model.Should().StartWith("eu.anthropic.");

    [Fact]
    public async Task Lists_SentAsNull_AreEmptyOrRefused_NeverAnError()
    {
        var basics = await SetUp();
        var year = basics.FiscalYears.Single().Id;
        (await SendAsync(new SaveBudget(ClubId, year, new SaveBudgetModel { Lines = null! }))).HasBudget.Should().BeFalse();

        await SendAsync(new SaveTaxLimits(ClubId, new SaveTaxLimitsModel { Limits = [new TaxLimitModel { Name = "Own", Limit = 1_000_00, Measure = TaxLimitMeasure.Income, Period = TaxLimitPeriod.FiscalYear, Spheres = null!, CategoryIds = [Category(basics, "4400").Id] }] }));
        (await SendAsync(new GetTaxLimits(ClubId, year, Now))).Limits.Should().ContainSingle(l => l.Name == "Own");

        await Rejected(() => SendAsync(new SaveTaxLimits(ClubId, new SaveTaxLimitsModel { Limits = [null!] })), AccountingErrorCode.AccountingTaxLimitInvalid);
        await Rejected(() => SendAsync(new SaveTaxLimits(ClubId, new SaveTaxLimitsModel { Limits = [new TaxLimitModel { Name = "None", Limit = 1, Measure = TaxLimitMeasure.Income, Period = TaxLimitPeriod.FiscalYear, Spheres = null!, CategoryIds = null! }] })),
            AccountingErrorCode.AccountingTaxLimitInvalid);
        await Rejected(() => SendAsync(new SaveTaxLimits(ClubId, new SaveTaxLimitsModel { Limits = [new TaxLimitModel { Name = "Many", Limit = 1, CategoryIds = [.. Enumerable.Range(1, 501)] }] })),
            AccountingErrorCode.AccountingTaxLimitInvalid);
    }

    [Fact]
    public void Photo_IsScaledDownForTheReader()
    {
        using var bitmap = new SKBitmap(4000, 2000);
        using var data = bitmap.Encode(SKEncodedImageFormat.Png, 100);

        var jpeg = BedrockReceiptReader.ToJpeg(data.ToArray())!;

        using var scaled = SKBitmap.Decode(jpeg);
        (scaled.Width, scaled.Height).Should().Be((1568, 784));
        BedrockReceiptReader.ToJpeg([1, 2, 3]).Should().BeNull();
    }

    // ---------- exports ----------

    [Fact]
    public async Task Datev_NeedsTheNumbers_AndWritesARowPerLine()
    {
        var basics = await SetUp(Country.Germany);
        var year = basics.FiscalYears.Single().Id;
        async Task<string[]> Export() => CodePagesEncodingProvider.Instance.GetEncoding(1252)!.GetString((await SendAsync(new ExportDatev(ClubId, year, Now))).Data).Split("\r\n");
        await Book(basics, "4400", 119_00, new DateOnly(2026, 2, 1), vat: 1900, text: "Bande \"Süd\"; Platz 1", name: "Müller GmbH");
        await Book(basics, "5110", 24_95, new DateOnly(2026, 2, 21), vat: 700);
        await Book(basics, "4000", -50_00, new DateOnly(2026, 3, 1));
        var cancelled = await Book(basics, "4000", 77_00);
        await SendAsync(new CancelAccountingEntry(ClubId, TreasurerUserId, cancelled.Id, "Typo", Now));

        await Rejected(Export, AccountingErrorCode.AccountingDatevNumbersInvalid);
        await Rejected(() => Options(consultant: 1000, client: 1), AccountingErrorCode.AccountingDatevNumbersInvalid);
        await Options(vat: true, consultant: 29098, client: 55003);
        var bank = basics.MoneyAccounts.First(a => a.Kind == MoneyAccountKind.Bank);
        (await Rejected(Export, AccountingErrorCode.AccountingDatevAccountsInvalid)).Message.Should().NotBeEmpty();
        await Rejected(() => SendAsync(new UpdateMoneyAccount(ClubId, bank.Id, new SaveMoneyAccountModel { Name = bank.Name, Kind = bank.Kind, LedgerNumber = "12a" })), AccountingErrorCode.AccountingLedgerNumberInvalid);
        await SendAsync(new UpdateMoneyAccount(ClubId, bank.Id, new SaveMoneyAccountModel { Name = bank.Name, Kind = bank.Kind, LedgerNumber = "1200" }));

        var lines = await Export();

        lines[0].Should().StartWith("\"EXTF\";700;21;\"Buchungsstapel\";13;20261106110000000;;").And.Contain(";29098;55003;20260101;4;20260101;20261231;");
        lines[0].Split(';').Should().HaveCount(31);
        lines[1].Split(';').Should().HaveCount(125).And.StartWith("Umsatz (ohne Soll/Haben-Kz)").And.EndWith("Abw. Skontokonto");
        lines[1].Split(';')[113].Should().Be("Festschreibung");
        lines[2].Should().StartWith("119,00;\"S\";\"EUR\";;;;1200;4400;\"3\";0102;\"1\";;;\"Müller GmbH: Bande \"\"Süd\"\"; Platz 1\";");
        lines[3].Should().StartWith("24,95;\"H\";\"EUR\";;;;1200;5110;\"8\";2102;\"2\";").And.Match(l => l.Split(';').Length == 125);
        lines[4].Should().StartWith("50,00;\"H\";\"EUR\";;;;1200;4000;\"\";0103;", "a refund goes the other way");
        lines.Should().HaveCount(6, "the cancelled entry is left out and the file ends with a line break");
    }

    [Fact]
    public async Task Datev_TextStartsWithNothingASpreadsheetWouldRun()
    {
        var basics = await SetUp(Country.Germany);
        await Options(consultant: 29098, client: 55003);
        var bank = basics.MoneyAccounts.First(a => a.Kind == MoneyAccountKind.Bank);
        await SendAsync(new UpdateMoneyAccount(ClubId, bank.Id, new SaveMoneyAccountModel { Name = bank.Name, Kind = bank.Kind, LedgerNumber = "1200" }));
        // As a payer's name from a bank line can be
        await Book(basics, "4400", 10_00, new DateOnly(2026, 2, 1), text: "Gift", name: "=HYPERLINK(\"http://x\")");

        var lines = CodePagesEncodingProvider.Instance.GetEncoding(1252)!.GetString((await SendAsync(new ExportDatev(ClubId, basics.FiscalYears.Single().Id, Now))).Data).Split("\r\n");

        lines[2].Split(';')[13].Should().Be("\"HYPERLINK(\"\"http://x\"\"): Gift\"");
    }

    [Fact]
    public async Task JournalCsv_HasEveryLine_AndNoFormulas()
    {
        var basics = await SetUp();
        await Book(basics, "5110", 12_00, vat: 2000, text: "=HYPERLINK(1)");
        await SendAsync(new CreateAccountingEntry(ClubId, TreasurerUserId, new SaveAccountingEntryModel
        {
            Date = new DateOnly(2026, 4, 1), Text = "Cash", Kind = AccountingEntryKind.Transfer, MoneyAccountId = Account(basics), ToMoneyAccountId = Account(basics, MoneyAccountKind.Cash), TransferAmountCents = 5_00,
        }, Now));

        var csv = Encoding.UTF8.GetString((await SendAsync(new ExportJournalCsv(ClubId, basics.FiscalYears.Single().Id))).Data);

        var rows = csv.TrimEnd().Split("\r\n");
        rows.Should().HaveCount(3);
        rows[1].Should().Contain(";'=HYPERLINK(1);").And.Contain("12").And.Contain("5110");
        rows[2].Should().StartWith("2;01.04.2026;Cash;");
    }

    [Fact]
    public async Task ReceiptsZip_NamesTheFilesAfterTheirEntry()
    {
        var basics = await SetUp();
        await Book(basics, "5110", 12_00, receiptIds: [(await Upload("ball/s.pdf")).Id]);
        await Upload("inbox.pdf");

        var result = await SendAsync(new ExportReceipts(ClubId, basics.FiscalYears.Single().Id));

        string path;
        await using (result.Stream)
        {
            path = ((FileStream)result.Stream).Name;
            using var zip = new ZipArchive(result.Stream, ZipArchiveMode.Read);
            zip.Entries.Should().HaveCount(2, "a receipt in the inbox belongs to no year");
            zip.Entries[0].Name.Should().StartWith("0001_").And.EndWith(".pdf");
            using var reader = new StreamReader(zip.Entries[0].Open());
            (await reader.ReadToEndAsync()).Should().StartWith("%PDF-1.7");
        }
        File.Exists(path).Should().BeFalse();
    }

    // ---------- donations ----------

    private static readonly SaveDonationSettingsModel Notice = new()
    {
        Address = "Am Sportplatz 1\n88131 Lindau", Place = "Lindau", TaxOffice = "Kempten", TaxNumber = "127/111/12345", NoticeDate = new DateOnly(2025, 5, 2), AssessmentPeriod = "2022 bis 2024", Purposes = "des Sports",
    };

    private Task<DonationCertificateDto> Certify(int entryId, DateTimeOffset? now = null)
        => SendAsync(new IssueDonationCertificate(ClubId, TreasurerUserId, new IssueDonationCertificateModel { EntryId = entryId, DonorName = "Eva Muster", DonorAddress = "Weg 1\n88131 Lindau" }, now ?? Now));

    [Fact]
    public async Task Certificates_AreIssuedOncePerDonation_WhileTheNoticeIsValid()
    {
        var basics = await SetUp(Country.Germany);
        var donation = await Book(basics, "4510", 150_00, name: "Eva Muster");
        var fee = await Book(basics, "4000", 100_00);
        await Rejected(() => Certify(donation.Id), AccountingErrorCode.AccountingDonationSettingsInvalid);
        (await SendAsync(new SaveDonationSettings(ClubId, Notice))).ValidUntil.Should().Be(new DateOnly(2030, 5, 2));
        await Rejected(() => Certify(donation.Id, new DateTimeOffset(2030, 5, 3, 10, 0, 0, TimeSpan.Zero)), AccountingErrorCode.AccountingDonationNoticeExpired);
        await Rejected(() => Certify(fee.Id), AccountingErrorCode.AccountingNotADonation);

        var certificate = await Certify(donation.Id);

        certificate.Should().BeEquivalentTo(new { Number = "2026-001", AmountCents = 150_00L, DonorName = "Eva Muster" }, o => o.ExcludingMissingMembers());
        await Rejected(() => Certify(donation.Id), AccountingErrorCode.AccountingDonationCertified);
        await Rejected(() => SendAsync(new CancelAccountingEntry(ClubId, TreasurerUserId, donation.Id, "Typo", Now)), AccountingErrorCode.AccountingDonationCertified);
        SaveAccountingEntryModel Changed(int amount, string text) => new()
        {
            Date = donation.Date, Text = text, Kind = AccountingEntryKind.Booking, MoneyAccountId = Account(basics), Lines = [new SaveAccountingEntryLineModel { CategoryId = Category(basics, "4510").Id, AmountCents = amount }],
        };
        await Rejected(() => SendAsync(new UpdateAccountingEntry(ClubId, TreasurerUserId, donation.Id, Changed(200_00, "Donation"), Now)), AccountingErrorCode.AccountingDonationCertified);
        await SendAsync(new UpdateAccountingEntry(ClubId, TreasurerUserId, donation.Id, Changed(150_00, "Donation for the youth"), Now));
        Encoding.ASCII.GetString((await SendAsync(new GetDonationCertificatePdf(ClubId, certificate.Id))).Data, 0, 5).Should().Be("%PDF-");

        // The category is no donation any more: the certificate can still be found and taken back
        await QueryAsync(ctx => ctx.AccountingCategories.Where(c => c.Number == "4510").ExecuteUpdateAsync(s => s.SetProperty(c => c.IsDonation, false)));
        var kept = await SendAsync(new GetDonations(ClubId, 2026));
        kept.Donations.Should().ContainSingle().Which.Should().BeEquivalentTo(new { AmountCents = 0L }, o => o.ExcludingMissingMembers());
        kept.Donations[0].Certificates.Should().ContainSingle();
        kept.Donors.Should().BeEmpty();
        await QueryAsync(ctx => ctx.AccountingCategories.Where(c => c.Number == "4510").ExecuteUpdateAsync(s => s.SetProperty(c => c.IsDonation, true)));

        await SendAsync(new CancelDonationCertificate(ClubId, certificate.Id, Now));
        (await Certify(donation.Id)).Number.Should().Be("2026-002", "a number is never used twice");
        (await SendAsync(new GetDonations(ClubId, 2026))).Donations.Single().Certificates.Select(c => c.Number).Should().Equal("2026-002", "2026-001");
    }

    [Fact]
    public async Task Donors_AreSummedByMember_WithTheirBirthDate()
    {
        var basics = await SetUp();
        await Book(basics, "4510", 50_00, memberId: TestDataSeed.Member1Id);
        await Book(basics, "4510", 25_00, new DateOnly(2026, 6, 1), memberId: TestDataSeed.Member1Id);
        await Book(basics, "4510", 10_00, name: "Bäckerei Huber");
        await Book(basics, "4000", 999_00, memberId: TestDataSeed.Member1Id);

        var donations = await SendAsync(new GetDonations(ClubId, 2026));

        donations.Should().BeEquivalentTo(new { ReportsDonors = true, CanCertify = false, TotalCents = 85_00L }, o => o.ExcludingMissingMembers());
        donations.Donors.Should().BeEquivalentTo(
        [
            new { Name = "us er", Birthday = (DateOnly?)new DateOnly(2000, 1, 1), Count = 2, TotalCents = 75_00L, IsComplete = true },
            new { Name = "Bäckerei Huber", Birthday = (DateOnly?)null, Count = 1, TotalCents = 10_00L, IsComplete = false },
        ]);
        donations.Donations.First(d => d.DonorMemberId is not null).DonorAddress.Should().Be("User St 1\n8010 Graz");
        (await SendAsync(new GetDonations(ClubId, 2025))).Donations.Should().BeEmpty();
        Encoding.UTF8.GetString((await SendAsync(new ExportDonors(ClubId, 2026))).Data).Should().Contain("01.01.2000");
        // No certificates outside Germany
        await Rejected(() => Certify(donations.Donations[0].EntryId), AccountingErrorCode.AccountingDonationSettingsInvalid);
    }

    [Theory]
    [InlineData(1_00, "ein Euro")]
    [InlineData(21_00, "einundzwanzig Euro")]
    [InlineData(100_01, "einhundert Euro und ein Cent")]
    [InlineData(150_20, "einhundertfünfzig Euro und zwanzig Cent")]
    [InlineData(1_217_00, "eintausendzweihundertsiebzehn Euro")]
    [InlineData(101_001_00, "einhunderteintausendeins Euro")]
    [InlineData(2_000_016_00, "zwei Millionen sechzehn Euro")]
    public void Amount_IsWrittenInWords(long cents, string words) => DonationCertificatePdf.AmountInWords(cents).Should().Be(words);
}

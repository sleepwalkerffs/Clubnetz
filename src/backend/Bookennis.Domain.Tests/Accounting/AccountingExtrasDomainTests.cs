using Bookennis.Domain.Accounting;
using Bookennis.Domain.Exceptions;
using Bookennis.Domain.User;
using FluentAssertions;
using Xunit;

namespace Bookennis.Domain.Tests.Accounting;

/// <summary>Tax limits, VAT, receipts from members, the budget and donation certificates.</summary>
public class AccountingExtrasDomainTests
{
    private static readonly DateTimeOffset Now = new(2026, 11, 6, 10, 0, 0, TimeSpan.Zero);

    private static void Rejected(Action act, AccountingErrorCode code)
        => act.Should().Throw<PreconditionException>().Which.ErrorCode.Should().Be(code.ToString());

    // ---------- tax limits ----------

    [Theory]
    [InlineData(Country.Austria, 7)]
    [InlineData(Country.Germany, 4)]
    [InlineData(Country.Switzerland, 2)]
    [InlineData(Country.UnitedStates, 0)]
    public void Defaults_FollowTheCountry_AndAreValid(Country country, int count)
    {
        var limits = TaxLimitDefaults.For(country, AccountingTemplate.CreateCategories(7, german: true).ToList());

        limits.Should().HaveCount(count);
        limits.Select(l => l.Key).Should().OnlyHaveUniqueItems();
        // The categories have no id yet (0), which is an id like any other here
        limits.Should().OnlyContain(l => l.IsActive);
        limits.ForEach(l => l.Checked().Should().BeEquivalentTo(l, o => o.Excluding(x => x.CategoryIds)));
    }

    [Fact]
    public void AustrianDefaults_HaveTheAmountsOfTheClubGuidelines()
    {
        var limits = TaxLimitDefaults.For(Country.Austria, []).ToDictionary(l => l.Kind);

        limits[TaxLimitKind.AustriaHarmfulTurnover].Limit.Should().Be(100_000_00);
        limits[TaxLimitKind.AustriaCanteenTurnover].Should().BeEquivalentTo(new { Limit = 30_000_00L, IsActive = false }, "without a canteen category there is nothing to count");
        limits[TaxLimitKind.AustriaCanteenDays].Should().BeEquivalentTo(new { Limit = 52L, IsManual = true });
        limits[TaxLimitKind.AustriaPartyHours].Should().BeEquivalentTo(new { Limit = 72L, IsManual = true });
        limits[TaxLimitKind.AustriaProfit].Should().BeEquivalentTo(new { Limit = 10_000_00L, Measure = TaxLimitMeasure.Profit });
        limits[TaxLimitKind.AustriaSmallBusiness].Limit.Should().Be(55_000_00);
        limits[TaxLimitKind.AustriaDoubleEntry].Should().BeEquivalentTo(new { Limit = 1_000_000_00L, ConsecutiveYears = 2 });
    }

    [Fact]
    public void Limit_WarnsBeforeItIsReached_AndTwoYearsNeedBoth()
    {
        var limit = new TaxLimit { Key = "a", Limit = 100, WarnPercent = 80 };
        TaxLimitMath.State(limit, 79, 0).Should().Be(TaxLimitState.Ok);
        TaxLimitMath.State(limit, 80, 0).Should().Be(TaxLimitState.Near);
        TaxLimitMath.State(limit, 100, 0).Should().Be(TaxLimitState.Near, "exactly the limit is still allowed");
        TaxLimitMath.State(limit, 101, 0).Should().Be(TaxLimitState.Reached);
        TaxLimitMath.State(limit, -500, 0).Should().Be(TaxLimitState.Ok);

        var twoYears = limit with { ConsecutiveYears = 2 };
        TaxLimitMath.State(twoYears, 101, 100).Should().Be(TaxLimitState.Near);
        TaxLimitMath.State(twoYears, 101, 101).Should().Be(TaxLimitState.Reached);
        TaxLimitMath.State(twoYears, 10, 101).Should().Be(TaxLimitState.Ok);
    }

    [Fact]
    public void Limit_NeedsAnAmountAndWhatCounts()
    {
        var valid = new TaxLimit { Key = "own", Name = " Bar ", Limit = 1, Spheres = [TaxSphere.CommercialOperation] };

        valid.Checked().Name.Should().Be("Bar");
        Rejected(() => (valid with { Name = " " }).Checked(), AccountingErrorCode.AccountingTaxLimitInvalid);
        Rejected(() => (valid with { Limit = 0 }).Checked(), AccountingErrorCode.AccountingTaxLimitInvalid);
        Rejected(() => (valid with { WarnPercent = 101 }).Checked(), AccountingErrorCode.AccountingTaxLimitInvalid);
        Rejected(() => (valid with { ConsecutiveYears = 3 }).Checked(), AccountingErrorCode.AccountingTaxLimitInvalid);
        Rejected(() => (valid with { Key = "" }).Checked(), AccountingErrorCode.AccountingTaxLimitInvalid);
        Rejected(() => (valid with { Spheres = [] }).Checked(), AccountingErrorCode.AccountingTaxLimitInvalid);
        (valid with { Spheres = [], IsActive = false }).Checked().IsActive.Should().BeFalse("a limit that is off may wait for its categories");
        (valid with { Measure = TaxLimitMeasure.Days }).Checked().Spheres.Should().BeEmpty("days are entered by hand");
    }

    // ---------- VAT ----------

    [Theory]
    [InlineData(12_000, 2000, 2_000)]
    [InlineData(11_900, 1900, 1_900)]
    [InlineData(100, 1000, 9)]
    [InlineData(-12_000, 2000, -2_000)]
    [InlineData(10_810, 810, 810)]
    [InlineData(12_000, 0, 0)]
    [InlineData(12_000, null, 0)]
    public void Vat_IsAPartOfTheGrossAmount(int gross, int? rate, int vat) => Vat.Included(gross, rate).Should().Be(vat);

    [Fact]
    public void VatRate_IsBetweenZeroAndThirtyPercent()
    {
        Vat.CheckedRate(null).Should().BeNull();
        Vat.CheckedRate(3000).Should().Be(3000);
        Rejected(() => Vat.CheckedRate(3001), AccountingErrorCode.AccountingVatRateInvalid);
        Rejected(() => Vat.CheckedRate(-1), AccountingErrorCode.AccountingVatRateInvalid);
    }

    // ---------- receipts from members ----------

    private static ExpenseClaim.ClaimData Balls(string? purpose = "Balls", int amount = 2_450, string? iban = "AT61 1904 3002 3457 3201", ExpensePaidBy paidBy = ExpensePaidBy.Member)
        => new(purpose, amount, new DateOnly(2026, 11, 5), paidBy, iban);

    [Fact]
    public void Claim_IsCheckedAndKeepsTheIbanOnlyWhenTheMemberPaid()
    {
        new ExpenseClaim(7, 1, "Anna", Balls(), Now).Iban.Should().Be("AT611904300234573201");
        new ExpenseClaim(7, 1, "Anna", Balls(iban: null), Now).Iban.Should().BeNull();
        new ExpenseClaim(7, 1, "Anna", Balls(paidBy: ExpensePaidBy.Club), Now).Iban.Should().BeNull();
        Rejected(() => _ = new ExpenseClaim(7, 1, "Anna", Balls(purpose: " "), Now), AccountingErrorCode.AccountingTextInvalid);
        Rejected(() => _ = new ExpenseClaim(7, 1, "Anna", Balls(amount: 0), Now), AccountingErrorCode.AccountingAmountInvalid);
        Rejected(() => _ = new ExpenseClaim(7, 1, "Anna", Balls(iban: "AT00 1234"), Now), AccountingErrorCode.AccountingIbanInvalid);
    }

    [Fact]
    public void Claim_GoesBackAndForth_UntilItIsDecided()
    {
        var claim = new ExpenseClaim(7, 1, "Anna", Balls(), Now);

        Rejected(() => claim.Ask(" ", 2, Now), AccountingErrorCode.AccountingExpenseClaimNoteInvalid);
        claim.Ask("What for?", 2, Now);
        claim.Status.Should().Be(ExpenseClaimStatus.Question);
        claim.Resubmit(Balls("Balls for the youth"), Now);
        claim.Status.Should().Be(ExpenseClaimStatus.Submitted);

        claim.Approve(null, 2, Now);
        Rejected(() => claim.Resubmit(Balls(), Now), AccountingErrorCode.AccountingExpenseClaimNotOpen);
        Rejected(() => claim.Approve(null, 2, Now), AccountingErrorCode.AccountingExpenseClaimNotOpen);
        claim.IsOpenForTreasurer.Should().BeTrue("it still has to be paid");
        claim.Reject("No receipt", 2, Now);
        Rejected(() => claim.Ask("Hello?", 2, Now), AccountingErrorCode.AccountingExpenseClaimNotOpen);
        Rejected(claim.EnsureOpenForTreasurer, AccountingErrorCode.AccountingExpenseClaimNotOpen);
    }

    // ---------- budget ----------

    [Fact]
    public void BudgetLine_NeedsAnOpenYearAndAnAmount()
    {
        var year = FiscalYear.First(7, 1, 2026, new DateOnly(2026, 11, 6));
        Rejected(() => _ = new BudgetLine(year, 1, null, 0), AccountingErrorCode.AccountingAmountInvalid);
        new BudgetLine(year, 1, null, 5).AmountCents.Should().Be(5);

        year.Close(null, 1, Now);
        Rejected(() => _ = new BudgetLine(year, 1, null, 5), AccountingErrorCode.AccountingFiscalYearClosed);
    }

    // ---------- donations ----------

    private static DonationSettings.SettingsData Notice(DonationNoticeKind kind = DonationNoticeKind.Exemption, string? period = "2022 bis 2024", string? purposes = "des Sports")
        => new("Am Sportplatz 1\n88131 Lindau", "Lindau", "Kempten", "127/111/12345", kind, new DateOnly(2025, 5, 2), period, purposes, false);

    [Fact]
    public void Addresses_FitOnTheCertificate()
    {
        Rejected(() => _ = new DonationSettings(7, Notice() with { Address = "1\n2\n3\n4\n5\n6" }), AccountingErrorCode.AccountingDonationSettingsInvalid);
        _ = new DonationSettings(7, Notice() with { Address = "1\n2\n3\n4\n5" });

        DonationCertificate Certificate(string name, string address) => new(7, 2026, 1, new DonationCertificate.CertificateData(1, null, name, address, 100, new DateOnly(2026, 3, 1), false), null, Now);
        Rejected(() => Certificate("Anna", "1\n2\n3\n4\n5\n6"), AccountingErrorCode.AccountingDonorInvalid);
        Rejected(() => Certificate("Anna\nMaier", "Street 1"), AccountingErrorCode.AccountingDonorInvalid);
        Certificate("Anna Maier", "1\r\n2\r\n3\r\n4\r\n5").DonorAddress.Should().Be("1\n2\n3\n4\n5");
    }

    [Fact]
    public void ExpenseClaim_Rejected_KeepsNoAccount()
    {
        var claim = new ExpenseClaim(7, 1, "Anna", new ExpenseClaim.ClaimData("Balls", 100, new DateOnly(2026, 3, 1), ExpensePaidBy.Member, "AT61 1904 3002 3457 3201"), Now);
        claim.Reject("Private", 2, Now);
        claim.Iban.Should().BeNull();
    }

    [Fact]
    public void DonationNotice_IsValidForFiveOrThreeYears()
    {
        var exemption = new DonationSettings(7, Notice());
        exemption.ValidUntil.Should().Be(new DateOnly(2030, 5, 2));
        exemption.EnsureValidOn(new DateOnly(2030, 5, 2));
        Rejected(() => exemption.EnsureValidOn(new DateOnly(2030, 5, 3)), AccountingErrorCode.AccountingDonationNoticeExpired);
        Rejected(() => exemption.EnsureValidOn(new DateOnly(2025, 5, 1)), AccountingErrorCode.AccountingDonationNoticeExpired);

        var statutes = new DonationSettings(7, Notice(DonationNoticeKind.Statutes, period: null));
        statutes.ValidUntil.Should().Be(new DateOnly(2028, 5, 2));

        Rejected(() => _ = new DonationSettings(7, Notice(period: null)), AccountingErrorCode.AccountingDonationSettingsInvalid);
        Rejected(() => _ = new DonationSettings(7, Notice(purposes: " ")), AccountingErrorCode.AccountingDonationSettingsInvalid);
    }

    [Theory]
    [InlineData("des Sports", "des Sports")]
    [InlineData("Förderung des Sports", "des Sports")]
    [InlineData(" zur Förderung des Sports ", "des Sports")]
    public void DonationSettings_DropTheWordsTheCertificateWritesItself(string typed, string kept)
    {
        var settings = new DonationSettings(7, Notice(purposes: typed) with { TaxOffice = "Finanzamt Kempten" });
        settings.Purposes.Should().Be(kept);
        settings.TaxOffice.Should().Be("Kempten");
    }

    [Fact]
    public void DonationCertificate_NeedsADonorAndAnAmount_AndItsPdfIsSetOnce()
    {
        static DonationCertificate Issue(string? name = "Eva Muster", string? address = "Weg 1", long amount = 5_000)
            => new(7, 2026, 1, new DonationCertificate.CertificateData(1, null, name, address, amount, new DateOnly(2026, 3, 1), false), 2, Now);

        Rejected(() => Issue(name: " "), AccountingErrorCode.AccountingDonorInvalid);
        Rejected(() => Issue(address: null), AccountingErrorCode.AccountingDonorInvalid);
        Rejected(() => Issue(amount: 0), AccountingErrorCode.AccountingNotADonation);

        var certificate = Issue();
        certificate.Number.Should().Be("2026-001");
        certificate.SetPdf([1]);
        FluentActions.Invoking(() => certificate.SetPdf([2])).Should().Throw<InvalidOperationException>();
        certificate.Cancel(Now);
        certificate.IsActive.Should().BeFalse();
    }
}

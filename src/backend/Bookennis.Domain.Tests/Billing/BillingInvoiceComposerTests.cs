using Bookennis.Domain.Billing;
using FluentAssertions;
using Xunit;
using static Bookennis.Domain.Tests.Billing.BillingTestData;

namespace Bookennis.Domain.Tests.Billing;

public class BillingInvoiceComposerTests
{
    private readonly BillingPriceList _priceList = InitialPriceList();

    [Fact]
    public void FullYear_HasCourtsAndMembers()
    {
        var subscription = Subscription(_priceList, ClubModules.All);

        var lines = BillingInvoiceComposer.Year(subscription, _priceList, 2027, 12, 8, 600, null);

        lines.Should().Equal(
            new BillingInvoiceLine(BillingLineKind.Courts, 8, 8500, 68_000, [.. ClubModules.All], ["komplett"]),
            new BillingInvoiceLine(BillingLineKind.Members, 600, 100, 60_000));
        lines.Sum(l => l.AmountCents).Should().Be(128_000);
    }

    [Fact]
    public void FoundingClub_WithThirtyPercent_Pays896()
    {
        var subscription = Subscription(_priceList, ClubModules.All, discountPercent: 30);

        var lines = BillingInvoiceComposer.Year(subscription, _priceList, 2027, 12, 8, 600, null);

        lines.Last().Should().Be(new BillingInvoiceLine(BillingLineKind.ClubDiscount, 1, -38_400, -38_400, Percent: 30));
        lines.Sum(l => l.AmountCents).Should().Be(89_600);
    }

    [Fact]
    public void FirstYearDiscount_OnlyInTheStartYear()
    {
        var subscription = Subscription(_priceList, ClubModules.All, firstYearDiscount: true);

        var first = BillingInvoiceComposer.Year(subscription, _priceList, 2027, 12, 8, 600, null);
        var second = BillingInvoiceComposer.Year(subscription, _priceList, 2028, 12, 8, 600, null);

        first.Should().ContainSingle(l => l.Kind == BillingLineKind.FirstYearDiscount)
            .Which.Should().Be(new BillingInvoiceLine(BillingLineKind.FirstYearDiscount, 1, -64_000, -64_000, Percent: 50));
        first.Sum(l => l.AmountCents).Should().Be(64_000);
        second.Should().NotContain(l => l.Kind == BillingLineKind.FirstYearDiscount);
        second.Sum(l => l.AmountCents).Should().Be(128_000);
    }

    [Fact]
    public void FirstYearDiscount_NotWhenDisabled()
    {
        var subscription = Subscription(_priceList, ClubModules.All, firstYearDiscount: false);

        BillingInvoiceComposer.Year(subscription, _priceList, 2027, 12, 8, 600, null)
            .Should().NotContain(l => l.Kind == BillingLineKind.FirstYearDiscount);
    }

    [Fact]
    public void FirstYearAndClubDiscount_ClubDiscountIsTakenFromWhatIsLeft()
    {
        var subscription = Subscription(_priceList, ClubModules.All, discountPercent: 30, firstYearDiscount: true);

        var lines = BillingInvoiceComposer.Year(subscription, _priceList, 2027, 12, 8, 600, null);

        lines.Select(l => l.Kind).Should().Equal(BillingLineKind.Courts, BillingLineKind.Members, BillingLineKind.FirstYearDiscount, BillingLineKind.ClubDiscount);
        lines.Single(l => l.Kind == BillingLineKind.ClubDiscount).AmountCents.Should().Be(-19_200);
        lines.Sum(l => l.AmountCents).Should().Be(44_800);
    }

    [Fact]
    public void TinyClub_GetsAMinimumLine()
    {
        var subscription = Subscription(_priceList, []);

        var lines = BillingInvoiceComposer.Year(subscription, _priceList, 2027, 12, 2, 30, null);

        lines.Should().ContainSingle(l => l.Kind == BillingLineKind.Minimum)
            .Which.Should().Be(new BillingInvoiceLine(BillingLineKind.Minimum, 1, 12_100, 12_100));
        lines.Sum(l => l.AmountCents).Should().Be(24_900);
    }

    [Fact]
    public void StartInJuly_PaysHalfTheYear()
    {
        var subscription = Subscription(_priceList, Clubleben);

        var lines = BillingInvoiceComposer.Year(subscription, _priceList, 2027, 6, 4, 150, null);

        lines.Should().ContainSingle(l => l.Kind == BillingLineKind.PartOfYear)
            .Which.Should().Be(new BillingInvoiceLine(BillingLineKind.PartOfYear, 1, -20_300, -20_300, Months: 6));
        lines.Sum(l => l.AmountCents).Should().Be(20_300);
    }

    [Fact]
    public void Credit_IsTakenOffAndUsedUp()
    {
        var subscription = Subscription(_priceList, Clubleben);
        subscription.SetTerms(0, false, 10_000, 2029);

        var lines = BillingInvoiceComposer.Year(subscription, _priceList, 2027, 12, 4, 150, null);

        lines.Last().Should().Be(new BillingInvoiceLine(BillingLineKind.Credit, 1, -10_000, -10_000));
        lines.Sum(l => l.AmountCents).Should().Be(30_600);
        subscription.CreditCents.Should().Be(0);
    }

    [Fact]
    public void CreditAboveTheTotal_CoversItAndTheRestStays()
    {
        var subscription = Subscription(_priceList, Clubleben, discountPercent: 10);
        subscription.SetTerms(10, false, 50_000, 2029);

        var lines = BillingInvoiceComposer.Year(subscription, _priceList, 2027, 12, 4, 150, null);

        // 406 € - 10 % = 365.40 €, all of it from the credit
        lines.Last().Should().Be(new BillingInvoiceLine(BillingLineKind.Credit, 1, -36_540, -36_540));
        lines.Sum(l => l.AmountCents).Should().Be(0);
        subscription.CreditCents.Should().Be(50_000 - 36_540);
    }

    [Fact]
    public void MoreMembersThanPaidFor_AreChargedWithTheNextYear()
    {
        var subscription = Subscription(_priceList, ClubModules.All);
        var topUp = new BillingInvoiceComposer.MemberTopUp(2027, _priceList, 8, 600, 650, ClubModules.All);

        var lines = BillingInvoiceComposer.Year(subscription, _priceList, 2028, 12, 8, 650, topUp);

        lines.Should().ContainSingle(l => l.Kind == BillingLineKind.AddedMembers)
            .Which.Should().Be(new BillingInvoiceLine(BillingLineKind.AddedMembers, 50, 100, 5000, Year: 2027));
        lines.Sum(l => l.AmountCents).Should().Be(68_000 + 65_000 + 5000);
    }

    [Fact]
    public void NoMoreMembersThanPaidFor_NoTopUpLine()
    {
        var subscription = Subscription(_priceList, ClubModules.All);
        var topUp = new BillingInvoiceComposer.MemberTopUp(2027, _priceList, 8, 600, 600, ClubModules.All);

        BillingInvoiceComposer.Year(subscription, _priceList, 2028, 12, 8, 600, topUp)
            .Should().NotContain(l => l.Kind == BillingLineKind.AddedMembers);
    }

    [Fact]
    public void MoreMembersStillUnderTheMinimum_NoTopUpLine()
    {
        var subscription = Subscription(_priceList, []);
        var topUp = new BillingInvoiceComposer.MemberTopUp(2027, _priceList, 2, 30, 50, []);

        BillingInvoiceComposer.Year(subscription, _priceList, 2028, 12, 2, 50, topUp)
            .Should().NotContain(l => l.Kind == BillingLineKind.AddedMembers);
    }

    [Fact]
    public void ModuleAddedInJuly_PaysTheDifferenceForHalfAYear()
    {
        var subscription = Subscription(_priceList, Clubleben);
        subscription.MarkBilled(2027, 6, 250);

        var lines = BillingInvoiceComposer.AddedModules(subscription, _priceList, 2027, 6, [ClubModule.MemberManagement]);

        // 6 courts × 9 € = 54 € a year, half of it
        lines.Should().Equal(new BillingInvoiceLine(BillingLineKind.AddedModules, 6, 900, 2700, [ClubModule.MemberManagement], ["clubleben"], Months: 6));
    }

    [Fact]
    public void ModulesAddedThatCompleteKomplett_PayTheDifferenceToThePackage()
    {
        var subscription = Subscription(_priceList, Clubleben);
        subscription.MarkBilled(2027, 6, 250);

        var lines = BillingInvoiceComposer.AddedModules(subscription, _priceList, 2027, 12, Verwaltung);

        // Komplett 36 € instead of Clubleben 15 € per court
        lines.Should().Equal(new BillingInvoiceLine(BillingLineKind.AddedModules, 6, 2100, 12_600, [.. Verwaltung], ["komplett"], Months: 12));
    }

    [Fact]
    public void ModuleAddedUnderTheMinimum_CostsNothing()
    {
        var subscription = Subscription(_priceList, []);
        subscription.MarkBilled(2027, 2, 30);

        var lines = BillingInvoiceComposer.AddedModules(subscription, _priceList, 2027, 6, [ClubModule.Statistics]);

        lines.Should().ContainSingle().Which.AmountCents.Should().Be(0);
    }

    [Fact]
    public void AddedModules_InTheStartYear_GetTheFirstYearDiscount()
    {
        var subscription = Subscription(_priceList, Clubleben, firstYearDiscount: true);
        subscription.MarkBilled(2027, 6, 250);

        var lines = BillingInvoiceComposer.AddedModules(subscription, _priceList, 2027, 6, [ClubModule.MemberManagement]);

        lines.Select(l => l.Kind).Should().Equal(BillingLineKind.AddedModules, BillingLineKind.FirstYearDiscount);
        lines.Sum(l => l.AmountCents).Should().Be(1350);
    }

    [Fact]
    public void CourtsAddedInOctober_PayForThreeMonths()
    {
        var subscription = Subscription(_priceList, ClubModules.All);
        subscription.MarkBilled(2027, 6, 250);

        var lines = BillingInvoiceComposer.AddedCourts(subscription, _priceList, 2027, 3, 2);

        // 2 × 85 € = 170 € a year, a quarter of it
        lines.Should().Equal(new BillingInvoiceLine(BillingLineKind.AddedCourts, 2, 8500, 4250, [.. ClubModules.All], ["komplett"], Months: 3));
    }

    [Fact]
    public void CourtsAddedWithClubDiscount_GetTheDiscount()
    {
        var subscription = Subscription(_priceList, ClubModules.All, discountPercent: 30);
        subscription.MarkBilled(2028, 6, 250);

        var lines = BillingInvoiceComposer.AddedCourts(subscription, _priceList, 2028, 12, 2);

        lines.Sum(l => l.AmountCents).Should().Be(17_000 - 5100);
    }
}

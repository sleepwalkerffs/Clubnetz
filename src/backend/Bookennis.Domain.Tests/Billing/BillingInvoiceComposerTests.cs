using Bookennis.Domain.Billing;
using FluentAssertions;
using Xunit;
using static Bookennis.Domain.Tests.Billing.BillingTestData;

namespace Bookennis.Domain.Tests.Billing;

/// <summary>
/// Model B2: license 200 €, courts 1-3 59 €, 4-6 49 €, 7-9 39 €, from 10 29 €, 0.50 €/member, Komplett 36 €, Clubleben 15 € per court.
/// </summary>
public class BillingInvoiceComposerTests
{
    private readonly BillingPriceList _priceList = InitialPriceList();

    [Fact]
    public void FullYear_HasLicenseCourtTiersModulesAndMembers()
    {
        var subscription = Subscription(_priceList, ClubModules.All);

        var lines = BillingInvoiceComposer.Year(subscription, _priceList, 2027, 12, 8, 600, null);

        lines.Should().Equal(
            new BillingInvoiceLine(BillingLineKind.License, 1, 20_000, 20_000),
            new BillingInvoiceLine(BillingLineKind.Courts, 3, 5900, 17_700, FromCourt: 1),
            new BillingInvoiceLine(BillingLineKind.Courts, 3, 4900, 14_700, FromCourt: 4),
            new BillingInvoiceLine(BillingLineKind.Courts, 2, 3900, 7800, FromCourt: 7),
            new BillingInvoiceLine(BillingLineKind.Modules, 8, 3600, 28_800, [.. ClubModules.All], ["komplett"]),
            new BillingInvoiceLine(BillingLineKind.Members, 600, 50, 30_000));
        lines.Sum(l => l.AmountCents).Should().Be(119_000);
    }

    [Fact]
    public void BasisOnly_HasNoModulesLine()
    {
        var subscription = Subscription(_priceList, []);

        var lines = BillingInvoiceComposer.Year(subscription, _priceList, 2027, 12, 2, 140, null);

        lines.Should().Equal(
            new BillingInvoiceLine(BillingLineKind.License, 1, 20_000, 20_000),
            new BillingInvoiceLine(BillingLineKind.Courts, 2, 5900, 11_800, FromCourt: 1),
            new BillingInvoiceLine(BillingLineKind.Members, 140, 50, 7000));
        lines.Sum(l => l.AmountCents).Should().Be(38_800, "the small club of the price sheet");
    }

    [Fact]
    public void FoundingClub_WithTwentyPercent_Pays952()
    {
        var subscription = Subscription(_priceList, ClubModules.All, discountPercent: 20);

        var lines = BillingInvoiceComposer.Year(subscription, _priceList, 2027, 12, 8, 600, null);

        lines.Last().Should().Be(new BillingInvoiceLine(BillingLineKind.ClubDiscount, 1, -23_800, -23_800, Percent: 20));
        lines.Sum(l => l.AmountCents).Should().Be(95_200);
    }

    [Fact]
    public void StartInJuly_PaysHalfTheYear_LicenseIncluded()
    {
        var subscription = Subscription(_priceList, Clubleben);

        var lines = BillingInvoiceComposer.Year(subscription, _priceList, 2027, 6, 4, 150, null);

        // 561 € a year (the example of the price sheet), half of it
        lines.Should().ContainSingle(l => l.Kind == BillingLineKind.PartOfYear)
            .Which.Should().Be(new BillingInvoiceLine(BillingLineKind.PartOfYear, 1, -28_050, -28_050, Months: 6));
        lines.Sum(l => l.AmountCents).Should().Be(28_050);
    }

    [Fact]
    public void Credit_IsTakenOffAndUsedUp()
    {
        var subscription = Subscription(_priceList, Clubleben);
        subscription.SetTerms(0, 0, 10_000, 2029);

        var lines = BillingInvoiceComposer.Year(subscription, _priceList, 2027, 12, 4, 150, null);

        lines.Last().Should().Be(new BillingInvoiceLine(BillingLineKind.Credit, 1, -10_000, -10_000));
        lines.Sum(l => l.AmountCents).Should().Be(46_100);
        subscription.CreditCents.Should().Be(0);
    }

    [Fact]
    public void CreditAboveTheTotal_CoversItAndTheRestStays()
    {
        var subscription = Subscription(_priceList, Clubleben, discountPercent: 10);
        subscription.SetTerms(10, 0, 60_000, 2029);

        var lines = BillingInvoiceComposer.Year(subscription, _priceList, 2027, 12, 4, 150, null);

        // 561 € - 10 % = 504.90 €, all of it from the credit
        lines.Last().Should().Be(new BillingInvoiceLine(BillingLineKind.Credit, 1, -50_490, -50_490));
        lines.Sum(l => l.AmountCents).Should().Be(0);
        subscription.CreditCents.Should().Be(60_000 - 50_490);
    }

    [Fact]
    public void MoreMembersThanPaidFor_AreChargedWithTheNextYear()
    {
        var subscription = Subscription(_priceList, ClubModules.All);
        var topUp = new BillingInvoiceComposer.MemberTopUp(2027, _priceList, 8, 600, 650, ClubModules.All);

        var lines = BillingInvoiceComposer.Year(subscription, _priceList, 2028, 12, 8, 650, topUp);

        lines.Should().ContainSingle(l => l.Kind == BillingLineKind.AddedMembers)
            .Which.Should().Be(new BillingInvoiceLine(BillingLineKind.AddedMembers, 50, 50, 2500, Year: 2027));
        lines.Sum(l => l.AmountCents).Should().Be(119_000 + 2500 + 2500);
    }

    [Fact]
    public void MoreMembersInAPartYear_AreChargedForTheMonthsBilled()
    {
        var subscription = Subscription(_priceList, []);
        var topUp = new BillingInvoiceComposer.MemberTopUp(2027, _priceList, 2, 100, 150, [], Months: 6);

        var lines = BillingInvoiceComposer.Year(subscription, _priceList, 2028, 12, 2, 150, topUp);

        lines.Should().ContainSingle(l => l.Kind == BillingLineKind.AddedMembers)
            .Which.Should().Be(new BillingInvoiceLine(BillingLineKind.AddedMembers, 50, 50, 1250, Months: 6, Year: 2027));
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
    public void CourtsAddedInOctober_PayForThreeMonths()
    {
        var subscription = Subscription(_priceList, ClubModules.All);
        subscription.MarkBilled(2027, 6, 250);

        var lines = BillingInvoiceComposer.AddedCourts(subscription, _priceList, 2027, 3, 2);

        // Courts 7 and 8: 2 × 39 € + 2 × 36 € = 150 € a year, a quarter of it
        lines.Should().Equal(new BillingInvoiceLine(BillingLineKind.AddedCourts, 2, 15_000, 3750, [.. ClubModules.All], ["komplett"], Months: 3));
    }

    [Fact]
    public void CourtsAdded_ArePricedByTheTiersTheyFallInto()
    {
        var subscription = Subscription(_priceList, []);
        subscription.MarkBilled(2027, 2, 100);

        var lines = BillingInvoiceComposer.AddedCourts(subscription, _priceList, 2027, 12, 3);

        // Courts 3, 4 and 5: 59 € + 49 € + 49 €
        lines.Should().ContainSingle().Which.UnitCents.Should().Be(15_700);
        lines.Single().AmountCents.Should().Be(15_700);
    }

    [Fact]
    public void CourtsAddedWithClubDiscount_GetTheDiscount()
    {
        var subscription = Subscription(_priceList, ClubModules.All, discountPercent: 30);
        subscription.MarkBilled(2028, 6, 250);

        var lines = BillingInvoiceComposer.AddedCourts(subscription, _priceList, 2028, 12, 2);

        lines.Sum(l => l.AmountCents).Should().Be(15_000 - 4500);
    }

    [Fact]
    public void FirstYearDiscount_OfThePriceList_OnlyInTheStartYear()
    {
        var subscription = Subscription(_priceList, ClubModules.All, firstYearDiscountPercent: null);

        var first = BillingInvoiceComposer.Year(subscription, _priceList, 2027, 12, 8, 600, null);
        var second = BillingInvoiceComposer.Year(subscription, _priceList, 2028, 12, 8, 600, null);

        first.Last().Should().Be(new BillingInvoiceLine(BillingLineKind.FirstYearDiscount, 1, -23_800, -23_800, Percent: 20));
        first.Sum(l => l.AmountCents).Should().Be(95_200);
        second.Should().NotContain(l => l.Kind == BillingLineKind.FirstYearDiscount, "the first year is over");
    }

    [Fact]
    public void FirstYearDiscount_SetForTheClub_ReplacesThePriceList()
    {
        var subscription = Subscription(_priceList, ClubModules.All, firstYearDiscountPercent: 30);

        var lines = BillingInvoiceComposer.Year(subscription, _priceList, 2027, 12, 8, 600, null);

        lines.Last().Should().Be(new BillingInvoiceLine(BillingLineKind.FirstYearDiscount, 1, -35_700, -35_700, Percent: 30));
    }

    [Fact]
    public void FirstYearDiscount_SetToZeroForTheClub_IsNone()
    {
        var subscription = Subscription(_priceList, ClubModules.All, firstYearDiscountPercent: 0);

        BillingInvoiceComposer.Year(subscription, _priceList, 2027, 12, 8, 600, null)
            .Should().NotContain(l => l.Kind == BillingLineKind.FirstYearDiscount);
    }

    [Fact]
    public void FirstYearAndClubDiscount_ClubDiscountIsTakenFromWhatIsLeft()
    {
        var subscription = Subscription(_priceList, ClubModules.All, discountPercent: 10, firstYearDiscountPercent: null);

        var lines = BillingInvoiceComposer.Year(subscription, _priceList, 2027, 12, 8, 600, null);

        lines.TakeLast(2).Select(l => l.Kind).Should().Equal(BillingLineKind.FirstYearDiscount, BillingLineKind.ClubDiscount);
        lines.Single(l => l.Kind == BillingLineKind.ClubDiscount).AmountCents.Should().Be(-9520, "10 % of 952 €");
        lines.Sum(l => l.AmountCents).Should().Be(85_680);
    }

    [Fact]
    public void AddedModules_InTheStartYear_GetTheFirstYearDiscount()
    {
        var subscription = Subscription(_priceList, Clubleben, firstYearDiscountPercent: null);
        subscription.MarkBilled(2027, 6, 250);

        var lines = BillingInvoiceComposer.AddedModules(subscription, _priceList, 2027, 6, [ClubModule.MemberManagement]);

        lines.Select(l => l.Kind).Should().Equal(BillingLineKind.AddedModules, BillingLineKind.FirstYearDiscount);
        lines.Sum(l => l.AmountCents).Should().Be(2160, "27 € less 20 %");
    }

    [Fact]
    public void MoreMembersInTheFirstYear_GetItsDiscount()
    {
        var subscription = Subscription(_priceList, ClubModules.All);
        var topUp = new BillingInvoiceComposer.MemberTopUp(2027, _priceList, 8, 600, 650, ClubModules.All, DiscountPercent: 20);

        var lines = BillingInvoiceComposer.Year(subscription, _priceList, 2028, 12, 8, 650, topUp);

        lines.Should().ContainSingle(l => l.Kind == BillingLineKind.AddedMembers)
            .Which.Should().Be(new BillingInvoiceLine(BillingLineKind.AddedMembers, 50, 50, 2000, Percent: 20, Year: 2027));
    }
}

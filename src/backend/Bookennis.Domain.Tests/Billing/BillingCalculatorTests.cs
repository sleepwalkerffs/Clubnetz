using Bookennis.Domain.Billing;
using FluentAssertions;
using Xunit;
using static Bookennis.Domain.Tests.Billing.BillingTestData;

namespace Bookennis.Domain.Tests.Billing;

/// <summary>
/// The first price list (model B2): license 200 €, courts 1-3 59 €, 4-6 49 €, 7-9 39 €, from 10 29 €, 0.50 €/member; modules 6 €
/// (standard) or 9 € (premium) per court; packages Clubleben 15 €, Verwaltung 24 €, Komplett 36 € per court.
/// </summary>
public class BillingCalculatorTests
{
    private readonly BillingPriceList _priceList = InitialPriceList();

    /// <summary>The examples of the price sheet of 12 December 2026.</summary>
    [Theory]
    [InlineData(2, 140, false, 38_800)]
    [InlineData(2, 140, true, 46_000)]
    [InlineData(4, 200, false, 52_600)]
    [InlineData(4, 200, true, 67_000)]
    [InlineData(7, 400, false, 76_300)]
    [InlineData(7, 400, true, 101_500)]
    [InlineData(10, 600, false, 97_000)]
    [InlineData(10, 600, true, 133_000)]
    public void PriceSheetExamples(int courts, int members, bool allModules, long expectedCents)
        => BillingCalculator.YearPrice(_priceList, courts, members, allModules ? ClubModules.All : []).ListPriceCents.Should().Be(expectedCents);

    [Fact]
    public void FourCourtsAndClubleben_Cost561()
    {
        var price = BillingCalculator.YearPrice(_priceList, 4, 150, Clubleben);

        price.LicenseCents.Should().Be(20_000);
        price.CourtsCents.Should().Be(3 * 5900 + 4900);
        price.ModulesCents.Should().Be(4 * 1500);
        price.MembersCents.Should().Be(7500);
        price.ListPriceCents.Should().Be(56_100);
        price.Selection.Packages.Select(p => p.Key).Should().Equal("clubleben");
    }

    [Fact]
    public void Courts_AreCharged_TierByTier()
    {
        var price = BillingCalculator.YearPrice(_priceList, 7, 0, []);

        price.CourtTiers.Should().Equal(new CourtTierShare(1, 3, 5900), new CourtTierShare(4, 3, 4900), new CourtTierShare(7, 1, 3900));
        price.CourtTiers.Select(t => t.ToCourt).Should().Equal(3, 6, 7);
        price.CourtsCents.Should().Be(36_300, "3 × 59 € + 3 × 49 € + 1 × 39 €");
    }

    [Fact]
    public void TheLastTier_CoversEveryCourtAfterIt()
    {
        var price = BillingCalculator.YearPrice(_priceList, 14, 0, []);

        price.CourtTiers[^1].Should().Be(new CourtTierShare(10, 5, 2900));
        price.CourtsCents.Should().Be(3 * 5900 + 3 * 4900 + 3 * 3900 + 5 * 2900);
    }

    [Fact]
    public void NoCourts_CostTheLicenseAndTheMembers()
    {
        var price = BillingCalculator.YearPrice(_priceList, 0, 10, ClubModules.All);

        price.CourtTiers.Should().BeEmpty();
        price.ModulesCents.Should().Be(0);
        price.ListPriceCents.Should().Be(20_000 + 500);
    }

    [Fact]
    public void OneTier_IsAFlatPricePerCourt()
    {
        var flat = new BillingPriceList(new DateOnly(2027, 1, 1), BillingPriceList.Initial with { LicenseCents = 0, CourtTiers = [new(1, 4900)] });

        BillingCalculator.YearPrice(flat, 6, 0, []).CourtsCents.Should().Be(6 * 4900);
    }

    [Fact]
    public void NoModules_SelectsNothing()
    {
        var selection = BillingCalculator.Select(_priceList, []);

        selection.Packages.Should().BeEmpty();
        selection.SingleModules.Should().BeEmpty();
        selection.Modules.Should().BeEmpty();
        selection.PerCourtCents.Should().Be(0);
    }

    [Fact]
    public void AllThreeClublebenModules_TakeThePackage()
    {
        var selection = BillingCalculator.Select(_priceList, Clubleben);

        selection.Packages.Select(p => p.Key).Should().Equal("clubleben");
        selection.SingleModules.Should().BeEmpty();
        selection.Modules.Should().Equal(Clubleben);
        selection.PerCourtCents.Should().Be(1500);
    }

    [Fact]
    public void TwoStandardModules_StaySingle()
    {
        var selection = BillingCalculator.Select(_priceList, [ClubModule.Statistics, ClubModule.Clubhouse]);

        selection.Packages.Should().BeEmpty();
        selection.SingleModules.Should().Equal(ClubModule.Statistics, ClubModule.Clubhouse);
        selection.PerCourtCents.Should().Be(1200);
    }

    [Fact]
    public void TwoPremiumModules_StaySingle()
    {
        var selection = BillingCalculator.Select(_priceList, [ClubModule.MemberManagement, ClubModule.Accounting]);

        selection.Packages.Should().BeEmpty();
        selection.PerCourtCents.Should().Be(1800);
    }

    [Fact]
    public void AllSixModules_TakeKomplett()
    {
        var selection = BillingCalculator.Select(_priceList, ClubModules.All);

        selection.Packages.Select(p => p.Key).Should().Equal("komplett");
        selection.SingleModules.Should().BeEmpty();
        selection.Modules.Should().Equal(ClubModules.All);
        selection.PerCourtCents.Should().Be(3600);
    }

    [Fact]
    public void ClublebenAndTwoPremiumModules_TakeThePackageAndTwoSingles()
    {
        // Clubleben 15 € + 2 × 9 € = 33 € < Komplett 36 €
        var selection = BillingCalculator.Select(_priceList, [.. Clubleben, ClubModule.MemberManagement, ClubModule.OnlinePayments]);

        selection.Packages.Select(p => p.Key).Should().Equal("clubleben");
        selection.SingleModules.Should().Equal(ClubModule.MemberManagement, ClubModule.OnlinePayments);
        selection.PerCourtCents.Should().Be(3300);
    }

    [Fact]
    public void EqualPrice_TheSelectionWithMoreModulesWins()
    {
        // Verwaltung 24 € + 2 × 6 € = 36 € = Komplett: Komplett gives Statistics on top
        var selection = BillingCalculator.Select(_priceList, [ClubModule.SubscriptionPlanner, ClubModule.Clubhouse, .. Verwaltung]);

        selection.Packages.Select(p => p.Key).Should().Equal("komplett");
        selection.SingleModules.Should().BeEmpty();
        selection.Modules.Should().Equal(ClubModules.All);
        selection.PerCourtCents.Should().Be(3600);
    }

    [Fact]
    public void EqualPriceAndModules_FewerPackagesWin()
    {
        var data = BillingPriceList.Initial with
        {
            Packages =
            [
                new("clubleben", "Club life", "Clubleben", [.. Clubleben], 1500, 1),
                new("verwaltung", "Administration", "Verwaltung", [.. Verwaltung], 2400, 2),
                new("komplett", "Complete", "Komplett", [.. ClubModules.All], 3900, 3),
            ],
        };
        var priceList = new BillingPriceList(new DateOnly(2027, 1, 1), data);

        var selection = BillingCalculator.Select(priceList, ClubModules.All);

        selection.Packages.Select(p => p.Key).Should().Equal("komplett");
        selection.PerCourtCents.Should().Be(3900);
    }

    [Fact]
    public void DuplicateAndUnknownModules_AreIgnored()
    {
        var selection = BillingCalculator.Select(_priceList, [ClubModule.Clubhouse, ClubModule.Clubhouse, (ClubModule)99]);

        selection.SingleModules.Should().Equal(ClubModule.Clubhouse);
        selection.PerCourtCents.Should().Be(600);
    }

    [Theory]
    [InlineData(1, 12)]
    [InlineData(7, 6)]
    [InlineData(12, 1)]
    public void MonthsLeft_CountsTheCurrentMonth(int month, int expected)
    {
        BillingCalculator.MonthsLeft(new DateOnly(2027, month, 15)).Should().Be(expected);
        BillingCalculator.MonthsLeft(new DateOnly(2027, month, 1)).Should().Be(expected);
    }

    [Theory]
    [InlineData(24_900, 12, 24_900)]
    [InlineData(24_900, 13, 24_900)]
    [InlineData(24_900, 6, 12_450)]
    [InlineData(24_900, 5, 10_375)]
    [InlineData(1000, 1, 83)] // 83.33
    [InlineData(1000, 11, 917)] // 916.67
    [InlineData(6, 1, 1)] // 0.5 rounds away from zero
    [InlineData(18, 1, 2)] // 1.5 rounds away from zero
    [InlineData(24_900, 0, 0)]
    public void ShareOfYear_IsRoundedHalfAwayFromZero(long yearCents, int months, long expected)
    {
        BillingCalculator.ShareOfYear(yearCents, months).Should().Be(expected);
    }

    [Theory]
    [InlineData(128_000, 30, 38_400)]
    [InlineData(150, 1, 2)] // 1.5
    [InlineData(25, 10, 3)] // 2.5
    [InlineData(-25, 10, -3)]
    [InlineData(1234, 0, 0)]
    [InlineData(1234, 100, 1234)]
    public void PercentOf_IsRoundedHalfAwayFromZero(long cents, int percent, long expected)
    {
        BillingCalculator.PercentOf(cents, percent).Should().Be(expected);
    }

    [Fact]
    public void EnsureCounts_AcceptsTheLimits()
    {
        FluentActions.Invoking(() => BillingCalculator.EnsureCounts(0, 0)).Should().NotThrow();
        FluentActions.Invoking(() => BillingCalculator.EnsureCounts(BillingCalculator.MaxCourts, BillingCalculator.MaxMembers)).Should().NotThrow();
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(BillingCalculator.MaxCourts + 1)]
    public void EnsureCounts_RejectsInvalidCourts(int courts)
    {
        Rejected(() => BillingCalculator.EnsureCounts(courts, 10), BillingErrorCode.BillingInvalidCourtCount);
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(BillingCalculator.MaxMembers + 1)]
    public void EnsureCounts_RejectsInvalidMembers(int members)
    {
        Rejected(() => BillingCalculator.EnsureCounts(4, members), BillingErrorCode.BillingInvalidMemberCount);
    }

    [Fact]
    public void YearPrice_RejectsInvalidCounts()
    {
        Rejected(() => BillingCalculator.YearPrice(_priceList, 201, 10, []), BillingErrorCode.BillingInvalidCourtCount);
    }
}

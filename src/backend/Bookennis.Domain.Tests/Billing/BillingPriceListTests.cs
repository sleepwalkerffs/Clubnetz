using Bookennis.Domain.Billing;
using Bookennis.Domain.Exceptions;
using FluentAssertions;
using Xunit;
using static Bookennis.Domain.Tests.Billing.BillingTestData;

namespace Bookennis.Domain.Tests.Billing;

public class BillingPriceListTests
{
    private static BillingPriceList.PriceData WithPackages(params BillingPackage[] packages)
        => BillingPriceList.Initial with { Packages = packages };

    [Fact]
    public void Initial_HasTheStrategyPrices()
    {
        var priceList = InitialPriceList();

        priceList.Currency.Should().Be("eur");
        priceList.BasePerCourtCents.Should().Be(4900);
        priceList.PerMemberCents.Should().Be(100);
        priceList.MinimumCents.Should().Be(24_900);
        priceList.FirstYearDiscountPercent.Should().Be(50);
        priceList.PriceGuaranteeYears.Should().Be(3);
        priceList.PriceOf(ClubModule.Clubhouse).Should().Be(600);
        priceList.PriceOf(ClubModule.Accounting).Should().Be(900);
        priceList.Packages.Select(p => p.Key).Should().Equal("clubleben", "verwaltung", "komplett");
    }

    [Fact]
    public void MissingModulePrice_IsFree()
    {
        var priceList = new BillingPriceList(new DateOnly(2027, 1, 1), BillingPriceList.Initial with { ModulePrices = [new(ClubModule.Statistics, 700)] });

        priceList.ModulePrices.Should().HaveCount(ClubModules.All.Count);
        priceList.PriceOf(ClubModule.Statistics).Should().Be(700);
        priceList.PriceOf(ClubModule.Accounting).Should().Be(0);
    }

    [Fact]
    public void Packages_AreCleanedUpAndSorted()
    {
        var priceList = new BillingPriceList(new DateOnly(2027, 1, 1), WithPackages(
            new(" Komplett ", " Complete ", "Komplett", [.. ClubModules.All.Reverse()], 3600, 2),
            new("CLUB-leben", "Club life", "Clubleben", [ClubModule.Clubhouse, ClubModule.Statistics, ClubModule.Statistics], 1100, 1)));

        priceList.Packages.Select(p => p.Key).Should().Equal("club-leben", "komplett");
        priceList.Packages[0].Modules.Should().Equal(ClubModule.Statistics, ClubModule.Clubhouse);
        priceList.Packages[1].NameEn.Should().Be("Complete");
        priceList.Packages[1].Modules.Should().Equal(ClubModules.All);
    }

    [Fact]
    public void NegativePrice_IsRejected()
    {
        Rejected(() => new BillingPriceList(new DateOnly(2027, 1, 1), BillingPriceList.Initial with { BasePerCourtCents = -1 }),
            BillingErrorCode.BillingInvalidPrice);
    }

    [Fact]
    public void TooHighModulePrice_IsRejected()
    {
        var data = BillingPriceList.Initial with { ModulePrices = [new(ClubModule.Statistics, BillingPriceList.MaxPriceCents + 1)] };

        Rejected(() => new BillingPriceList(new DateOnly(2027, 1, 1), data), BillingErrorCode.BillingInvalidPrice);
    }

    [Fact]
    public void NegativePackagePrice_IsRejected()
    {
        Rejected(() => new BillingPriceList(new DateOnly(2027, 1, 1), WithPackages(new BillingPackage("a", "A", "A", [.. Clubleben], -5, 1))),
            BillingErrorCode.BillingInvalidPrice);
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(101)]
    public void InvalidFirstYearDiscount_IsRejected(int percent)
    {
        Rejected(() => new BillingPriceList(new DateOnly(2027, 1, 1), BillingPriceList.Initial with { FirstYearDiscountPercent = percent }),
            BillingErrorCode.BillingInvalidPercent);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(11)]
    public void InvalidPriceGuarantee_IsRejected(int years)
    {
        Rejected(() => new BillingPriceList(new DateOnly(2027, 1, 1), BillingPriceList.Initial with { PriceGuaranteeYears = years }),
            BillingErrorCode.BillingInvalidPercent);
    }

    [Fact]
    public void DuplicatePackageKey_IsRejected()
    {
        var data = WithPackages(
            new("clubleben", "Club life", "Clubleben", [.. Clubleben], 1500, 1),
            new(" Clubleben", "Club life 2", "Clubleben 2", [.. Verwaltung], 2400, 2));

        Action act = () => new BillingPriceList(new DateOnly(2027, 1, 1), data);

        Rejected(act, BillingErrorCode.BillingDuplicatePackage);
        act.Should().Throw<PreconditionException>().Which.ErrorDetails.Should().Equal("clubleben");
    }

    [Fact]
    public void PackageWithUnknownModule_IsRejected()
    {
        var data = WithPackages(new BillingPackage("x", "X", "X", [ClubModule.Statistics, ClubModule.Clubhouse, (ClubModule)99], 1000, 1));

        Rejected(() => new BillingPriceList(new DateOnly(2027, 1, 1), data), BillingErrorCode.BillingInvalidPackage);
    }

    [Theory]
    [InlineData("", "Club life", "Clubleben")]
    [InlineData("club leben", "Club life", "Clubleben")]
    [InlineData("club_leben", "Club life", "Clubleben")]
    [InlineData("clubleben", " ", "Clubleben")]
    [InlineData("clubleben", "Club life", "")]
    public void PackageWithoutKeyOrName_IsRejected(string key, string nameEn, string nameDe)
    {
        var data = WithPackages(new BillingPackage(key, nameEn, nameDe, [.. Clubleben], 1500, 1));

        Rejected(() => new BillingPriceList(new DateOnly(2027, 1, 1), data), BillingErrorCode.BillingInvalidPackage);
    }

    [Fact]
    public void PackageWithOneModule_IsRejected()
    {
        var data = WithPackages(new BillingPackage("solo", "Solo", "Solo", [ClubModule.Statistics, ClubModule.Statistics], 500, 1));

        Rejected(() => new BillingPriceList(new DateOnly(2027, 1, 1), data), BillingErrorCode.BillingInvalidPackage);
    }

    [Fact]
    public void TooManyPackages_AreRejected()
    {
        var packages = Enumerable.Range(1, BillingPriceList.MaxPackages + 1)
            .Select(i => new BillingPackage($"p{i}", "P", "P", [.. Clubleben], 1500, i))
            .ToArray();

        Rejected(() => new BillingPriceList(new DateOnly(2027, 1, 1), WithPackages(packages)), BillingErrorCode.BillingInvalidPackage);
    }

    [Fact]
    public void FailedUpdate_KeepsThePrices()
    {
        var priceList = InitialPriceList();

        Rejected(() => priceList.Update(BillingPriceList.Initial with { BasePerCourtCents = 5900, MinimumCents = -1 }), BillingErrorCode.BillingInvalidPrice);

        priceList.BasePerCourtCents.Should().Be(4900);
        priceList.MinimumCents.Should().Be(24_900);
    }

    [Fact]
    public void ValidOn_IsTheLatestVersionStartedBeforeTheDay()
    {
        var first = new BillingPriceList(new DateOnly(2027, 1, 1), BillingPriceList.Initial);
        var second = new BillingPriceList(new DateOnly(2028, 1, 1), BillingPriceList.Initial with { BasePerCourtCents = 5500 });
        BillingPriceList[] lists = [second, first];

        BillingPriceList.ValidOn(lists, new DateOnly(2026, 12, 31)).Should().BeNull();
        BillingPriceList.ValidOn(lists, new DateOnly(2027, 6, 1)).Should().BeSameAs(first);
        BillingPriceList.ValidOn(lists, new DateOnly(2028, 1, 1)).Should().BeSameAs(second);
    }

    [Fact]
    public void ModuleTiers_ThreeStandardAndThreePremium()
    {
        Clubleben.Should().OnlyContain(m => m.Tier() == ModuleTier.Standard);
        Verwaltung.Should().OnlyContain(m => m.Tier() == ModuleTier.Premium);
    }
}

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
    public void Initial_HasThePricesOfModelB2()
    {
        var priceList = InitialPriceList();

        priceList.Currency.Should().Be("eur");
        priceList.LicenseCents.Should().Be(20_000);
        priceList.CourtTiers.Should().Equal(new CourtTier(1, 5900), new CourtTier(4, 4900), new CourtTier(7, 3900), new CourtTier(10, 2900));
        priceList.PerMemberCents.Should().Be(50);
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
        Rejected(() => new BillingPriceList(new DateOnly(2027, 1, 1), BillingPriceList.Initial with { LicenseCents = -1 }),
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

    [Fact]
    public void NegativeCourtPrice_IsRejected()
    {
        Rejected(() => new BillingPriceList(new DateOnly(2027, 1, 1), BillingPriceList.Initial with { CourtTiers = [new(1, 5900), new(4, -1)] }),
            BillingErrorCode.BillingInvalidPrice);
    }

    [Fact]
    public void CourtTiers_AreSorted()
    {
        var priceList = new BillingPriceList(new DateOnly(2027, 1, 1), BillingPriceList.Initial with { CourtTiers = [new(5, 3000), new(1, 5000)] });

        priceList.CourtTiers.Should().Equal(new CourtTier(1, 5000), new CourtTier(5, 3000));
    }

    public static TheoryData<CourtTier[]> InvalidCourtTiers => new()
    {
        Array.Empty<CourtTier>(),
        new CourtTier[] { new(2, 5900) },
        new CourtTier[] { new(1, 5900), new(4, 4900), new(4, 3900) },
        new CourtTier[] { new(1, 5900), new(0, 4900) },
        new CourtTier[] { new(1, 5900), new(BillingCalculator.MaxCourts + 1, 2900) },
        new CourtTier[] { new(1, 4900), new(4, 5900) },
        Enumerable.Range(0, BillingPriceList.MaxCourtTiers + 1).Select(i => new CourtTier(1 + i, 5000)).ToArray(),
    };

    [Theory]
    [MemberData(nameof(InvalidCourtTiers))]
    public void InvalidCourtTiers_AreRejected(CourtTier[] tiers)
    {
        Rejected(() => new BillingPriceList(new DateOnly(2027, 1, 1), BillingPriceList.Initial with { CourtTiers = tiers }),
            BillingErrorCode.BillingInvalidCourtTiers);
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

        Rejected(() => priceList.Update(BillingPriceList.Initial with { LicenseCents = 30_000, CourtTiers = [new(2, 4900)] }),
            BillingErrorCode.BillingInvalidCourtTiers);

        priceList.LicenseCents.Should().Be(20_000);
        priceList.CourtTiers.Should().HaveCount(4);
    }

    [Fact]
    public void ValidOn_IsTheLatestVersionStartedBeforeTheDay()
    {
        var first = new BillingPriceList(new DateOnly(2027, 1, 1), BillingPriceList.Initial);
        var second = new BillingPriceList(new DateOnly(2028, 1, 1), BillingPriceList.Initial with { LicenseCents = 25_000 });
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

    [Theory]
    [InlineData(-1)]
    [InlineData(101)]
    public void InvalidFirstYearDiscount_IsRejected(int percent)
    {
        Rejected(() => new BillingPriceList(new DateOnly(2027, 1, 1), BillingPriceList.Initial with { FirstYearDiscountPercent = percent }),
            BillingErrorCode.BillingInvalidPercent);
    }

    [Fact]
    public void Initial_HasTwentyPercentOffTheFirstYear()
        => BillingPriceList.Initial.FirstYearDiscountPercent.Should().Be(20);
}

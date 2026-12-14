using Bookennis.Domain.Billing;
using FluentAssertions;
using Xunit;
using static Bookennis.Domain.Tests.Billing.BillingTestData;

namespace Bookennis.Domain.Tests.Billing;

public class ClubSubscriptionTests
{
    private static readonly DateTimeOffset Now = new(2027, 5, 3, 10, 0, 0, TimeSpan.Zero);
    private readonly BillingPriceList _priceList = InitialPriceList();

    [Fact]
    public void NewSubscription_KeepsThePriceListForTheGuarantee()
    {
        var subscription = Subscription(_priceList, [ClubModule.Accounting, ClubModule.Statistics, ClubModule.Statistics, (ClubModule)99]);

        subscription.ClubId.Should().Be(ClubId);
        subscription.PriceListId.Should().Be(PriceListId);
        subscription.GuaranteedUntilYear.Should().Be(2029);
        subscription.Modules.Should().Equal(ClubModule.Statistics, ClubModule.Accounting);
        subscription.IsActive.Should().BeTrue();
        subscription.PaidYear.Should().Be(0);
    }

    [Fact]
    public void AfterTheGuarantee_ANewPriceListIsNeeded()
    {
        var subscription = Subscription(_priceList, []);

        subscription.NeedsNewPriceList(2029).Should().BeFalse();
        subscription.NeedsNewPriceList(2030).Should().BeTrue();

        subscription.UsePriceList(InitialPriceList(9), 2030);

        subscription.PriceListId.Should().Be(9);
        subscription.GuaranteedUntilYear.Should().Be(2032);
        subscription.NeedsNewPriceList(2030).Should().BeFalse();
        subscription.NeedsNewPriceList(2033).Should().BeTrue();
    }

    [Fact]
    public void AddModules_KeepsEachOnceInOrder()
    {
        var subscription = Subscription(_priceList, [ClubModule.Clubhouse]);

        subscription.AddModules([ClubModule.Accounting, ClubModule.Clubhouse, ClubModule.Statistics]);

        subscription.Modules.Should().Equal(ClubModule.Statistics, ClubModule.Clubhouse, ClubModule.Accounting);
    }

    [Fact]
    public void RemoveModule_TakesItOff()
    {
        var subscription = Subscription(_priceList, Clubleben);

        subscription.RemoveModule(ClubModule.SubscriptionPlanner);

        subscription.Modules.Should().Equal(ClubModule.Statistics, ClubModule.Clubhouse);
    }

    [Fact]
    public void RemoveModule_NotBooked_IsRejected()
    {
        var subscription = Subscription(_priceList, Clubleben);

        Rejected(() => subscription.RemoveModule(ClubModule.Accounting), BillingErrorCode.BillingModuleNotBooked);
    }

    [Fact]
    public void MarkBilled_SetsYearCourtsAndMembers()
    {
        var subscription = Subscription(_priceList, []);

        subscription.MarkBilled(2027, 6, 250);

        subscription.PaidYear.Should().Be(2027);
        subscription.PaidCourts.Should().Be(6);
        subscription.PaidMembers.Should().Be(250);
        subscription.PaidUntil.Should().Be(new DateOnly(2027, 12, 31));
    }

    [Fact]
    public void MarkBilled_RejectsInvalidCounts()
    {
        var subscription = Subscription(_priceList, []);

        Rejected(() => subscription.MarkBilled(2027, 201, 250), BillingErrorCode.BillingInvalidCourtCount);
        subscription.PaidYear.Should().Be(0);
    }

    [Fact]
    public void CoversYear_OnlyTheYearsPaidFor()
    {
        var subscription = Subscription(_priceList, []);

        subscription.CoversYear(2027).Should().BeFalse();
        subscription.PaidUntil.Should().Be(new DateOnly(2026, 12, 31));

        subscription.MarkBilled(2027, 6, 250);

        subscription.CoversYear(2026).Should().BeFalse();
        subscription.CoversYear(2027).Should().BeTrue();
        subscription.CoversYear(2028).Should().BeFalse();

        subscription.MarkBilled(2028, 6, 250);

        subscription.CoversYear(2027).Should().BeTrue();
        subscription.CoversYear(2028).Should().BeTrue();
    }

    [Fact]
    public void AddCourts_RaisesThePaidCourts()
    {
        var subscription = Subscription(_priceList, []);
        subscription.MarkBilled(2027, 6, 250);

        subscription.AddCourts(2);

        subscription.PaidCourts.Should().Be(8);
        subscription.PaidMembers.Should().Be(250);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(BillingCalculator.MaxCourts - 5)]
    public void AddCourts_RejectsInvalidCounts(int courts)
    {
        var subscription = Subscription(_priceList, []);
        subscription.MarkBilled(2027, 6, 250);

        Rejected(() => subscription.AddCourts(courts), BillingErrorCode.BillingInvalidCourtCount);
        subscription.PaidCourts.Should().Be(6);
    }

    [Fact]
    public void Cancel_KeepsTheFirstTime()
    {
        var subscription = Subscription(_priceList, []);

        subscription.Cancel(Now);
        subscription.Cancel(Now.AddDays(3));

        subscription.Status.Should().Be(SubscriptionStatus.Cancelled);
        subscription.IsActive.Should().BeFalse();
        subscription.CancelledAt.Should().Be(Now);
    }

    [Fact]
    public void Resume_MakesItActiveAgain()
    {
        var subscription = Subscription(_priceList, []);
        subscription.Cancel(Now);

        subscription.Resume();

        subscription.Status.Should().Be(SubscriptionStatus.Active);
        subscription.CancelledAt.Should().BeNull();
    }

    [Fact]
    public void UseCredit_TakesAtMostWhatIsThere()
    {
        var subscription = Subscription(_priceList, []);
        subscription.SetTerms(0, 0, 5000, 2029);

        subscription.UseCredit(-10).Should().Be(0);
        subscription.UseCredit(3000).Should().Be(3000);
        subscription.UseCredit(3000).Should().Be(2000);
        subscription.CreditCents.Should().Be(0);
    }

    [Fact]
    public void SetTerms_RejectsInvalidValues()
    {
        var subscription = Subscription(_priceList, []);

        Rejected(() => subscription.SetTerms(101, 0, 0, 2029), BillingErrorCode.BillingInvalidPercent);
        Rejected(() => subscription.SetTerms(0, 0, -1, 2029), BillingErrorCode.BillingInvalidCredit);
        Rejected(() => subscription.SetTerms(0, 0, 0, 2025), BillingErrorCode.BillingInvalidStartYear);
    }

    [Fact]
    public void InvalidDiscount_IsRejected()
    {
        Rejected(() => Subscription(_priceList, [], discountPercent: -1), BillingErrorCode.BillingInvalidPercent);
    }

    [Fact]
    public void Contact_IsCleanedUp()
    {
        var contact = BillingContact.Create("  TC Vorderland ", "kassier@example.test", "Sportplatzweg 1", "6833", "Klaus", "at", "  ");

        contact.Name.Should().Be("TC Vorderland");
        contact.CountryCode.Should().Be("AT");
        contact.VatId.Should().BeNull();
    }

    [Theory]
    [InlineData("", "kassier@example.test", "AT")]
    [InlineData("TC Vorderland", "no email", "AT")]
    [InlineData("TC Vorderland", "Kassier <kassier@example.test>", "AT")]
    [InlineData("TC Vorderland", "kassier@example.test", "AUT")]
    public void Contact_Invalid_IsRejected(string name, string email, string countryCode)
    {
        Rejected(() => BillingContact.Create(name, email, "Sportplatzweg 1", "6833", "Klaus", countryCode, null), BillingErrorCode.BillingInvalidAddress);
    }

    [Fact]
    public void FirstYearDiscount_TheClubsOrThePriceLists()
    {
        Subscription(_priceList, [], firstYearDiscountPercent: null).FirstYearDiscountWith(_priceList).Should().Be(20);
        Subscription(_priceList, [], firstYearDiscountPercent: 35).FirstYearDiscountWith(_priceList).Should().Be(35);
        Subscription(_priceList, [], firstYearDiscountPercent: 0).FirstYearDiscountWith(_priceList).Should().Be(0);

        var subscription = Subscription(_priceList, [], firstYearDiscountPercent: 35);
        subscription.SetTerms(0, null, 0, 2029);
        subscription.FirstYearDiscountPercent.Should().BeNull();
        Rejected(() => subscription.SetTerms(0, 101, 0, 2029), BillingErrorCode.BillingInvalidPercent);
    }
}

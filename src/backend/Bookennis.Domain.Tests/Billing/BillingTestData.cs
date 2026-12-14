using Bookennis.Domain.Billing;
using Bookennis.Domain.Exceptions;
using Bookennis.Domain.Tests.TestUtils;
using FluentAssertions;

namespace Bookennis.Domain.Tests.Billing;

/// <summary>Shared data of the billing tests: the first price list and a subscription of a club in Vorarlberg.</summary>
internal static class BillingTestData
{
    public const int ClubId = 7;
    public const int PriceListId = 3;

    public static readonly ClubModule[] Clubleben = [ClubModule.Statistics, ClubModule.SubscriptionPlanner, ClubModule.Clubhouse];
    public static readonly ClubModule[] Verwaltung = [ClubModule.MemberManagement, ClubModule.OnlinePayments, ClubModule.Accounting];

    public static BillingPriceList InitialPriceList(int id = PriceListId)
    {
        var priceList = new BillingPriceList(new DateOnly(2027, 1, 1), BillingPriceList.Initial);
        priceList.SetId(id);
        return priceList;
    }

    public static BillingContact Contact()
        => BillingContact.Create("TC Vorderland", "kassier@example.test", "Sportplatzweg 1", "6833", "Klaus", "at", null);

    public static ClubSubscription Subscription(BillingPriceList priceList, IEnumerable<ClubModule> modules, int startYear = 2027,
        int discountPercent = 0, int? firstYearDiscountPercent = 0)
        => new(ClubId, priceList, startYear, modules, Contact(), discountPercent, firstYearDiscountPercent);

    public static void Rejected(Action act, BillingErrorCode code)
        => act.Should().Throw<PreconditionException>().Which.ErrorCode.Should().Be(code.ToString());
}

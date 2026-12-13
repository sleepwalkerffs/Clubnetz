using Bookennis.Api.Business.Billing.Stripe;
using Bookennis.Api.Business.Clubs;
using Bookennis.Api.Data;
using Bookennis.Domain.Billing;
using Bookennis.Domain.Exceptions;
using Bookennis.Domain.Members;
using Microsoft.EntityFrameworkCore;
using Dto = Bookennis.Shared.Controller.Billing;

namespace Bookennis.Api.Business.Billing;

/// <summary>
/// Reads for the billing. Every query filters the club itself and ignores the tenant filter, because the admin panel and the
/// background jobs have no tenant.
/// </summary>
public static class BillingQueries
{
    public static Task<int> CountCourts(this AppDbContext context, int clubId, CancellationToken cancellationToken)
        => context.Courts.IgnoreQueryFilters().CountAsync(c => c.ClubId == clubId, cancellationToken);

    /// <summary>Club members enrolled in the season that is running on <paramref name="day"/> (0 when none runs).</summary>
    public static Task<int> CountRegisteredMembers(this AppDbContext context, int clubId, DateOnly day, CancellationToken cancellationToken)
        => (from enrollment in context.MemberSeasons.IgnoreQueryFilters()
            join season in context.Seasons.IgnoreQueryFilters() on enrollment.SeasonId equals season.Id
            join member in context.ClubMembers.IgnoreQueryFilters() on enrollment.MemberId equals member.Id
            where season.ClubId == clubId && member.ClubId == clubId && member.MemberType == MemberType.ClubMember
                  && season.Period.From <= day && day <= season.Period.To
            select enrollment.MemberId)
           .Distinct()
           .CountAsync(cancellationToken);

    /// <summary>The most registered members on a day of <paramref name="year"/> (the nightly snapshots), or <c>null</c> without any.</summary>
    public static Task<int?> PeakMembers(this AppDbContext context, int clubId, int year, CancellationToken cancellationToken)
        => context.PeakMembers(clubId, new DateOnly(year, 1, 1), new DateOnly(year, 12, 31), cancellationToken);

    /// <summary>The most registered members on a day from <paramref name="from"/> to <paramref name="to"/>, or <c>null</c> without any snapshot.</summary>
    public static async Task<int?> PeakMembers(this AppDbContext context, int clubId, DateOnly from, DateOnly to, CancellationToken cancellationToken)
    {
        return await context.ClubUsageSnapshots.IgnoreQueryFilters()
            .Where(s => s.ClubId == clubId && s.Day >= from && s.Day <= to)
            .MaxAsync(s => (int?)s.RegisteredMembers, cancellationToken);
    }

    public static async Task<BillingPriceList> GetPriceListValidOn(this AppDbContext context, DateOnly day, CancellationToken cancellationToken)
        => await context.BillingPriceLists.Where(p => p.ValidFrom <= day).OrderByDescending(p => p.ValidFrom).FirstOrDefaultAsync(cancellationToken)
           ?? throw new PreconditionException(BillingErrorCode.BillingNoPriceList, "There is no price list.");

    /// <summary>
    /// An advisory lock on the renewal of a club's subscription until the transaction ends: the nightly job, the renewal run every few
    /// minutes and resuming a subscription may renew the same club at once, and only the first one bills the year.
    /// </summary>
    public static Task LockSubscriptionRenewal(this AppDbContext context, int clubId, CancellationToken cancellationToken)
    {
        var key = RenewalLockNamespace + clubId;
        return context.Database.ExecuteSqlAsync($"SELECT pg_advisory_xact_lock({key})", cancellationToken);
    }

    private const long RenewalLockNamespace = 0x42494C4CL << 32; // "BILL"

    public static Task<ClubSubscription?> GetSubscription(this AppDbContext context, int clubId, CancellationToken cancellationToken)
        => context.ClubSubscriptions.IgnoreQueryFilters().FirstOrDefaultAsync(s => s.ClubId == clubId, cancellationToken);

    public static async Task<ClubSubscription> GetRequiredSubscription(this AppDbContext context, int clubId, CancellationToken cancellationToken)
        => await context.GetSubscription(clubId, cancellationToken)
           ?? throw new PreconditionException(BillingErrorCode.BillingNoSubscription, "The club has no subscription.");

    /// <summary>Everything the billing page of a club shows. <paramref name="includeEndedGrants"/>: the admin panel shows the history.</summary>
    public static async Task<Dto.ClubBillingDto> LoadClubBilling(this AppDbContext context, IStripeBillingGateway gateway, int clubId, bool includeEndedGrants,
        CancellationToken cancellationToken)
    {
        var region = await context.GetClubRegion(clubId, cancellationToken);
        var today = region.Today();

        var grants = await context.ClubModuleGrants.IgnoreQueryFilters()
            .Where(g => g.ClubId == clubId && (includeEndedGrants || g.ValidUntil == null || g.ValidUntil >= today))
            .OrderBy(g => g.Module).ThenBy(g => g.ValidFrom)
            .ToListAsync(cancellationToken);

        var subscription = await context.GetSubscription(clubId, cancellationToken);
        var invoices = await context.ClubBillingInvoices.IgnoreQueryFilters()
            .Where(i => i.ClubId == clubId)
            .OrderByDescending(i => i.IssuedOn).ThenByDescending(i => i.Id)
            .ToListAsync(cancellationToken);

        var courts = await context.CountCourts(clubId, cancellationToken);
        var members = await context.CountRegisteredMembers(clubId, today, cancellationToken);
        var peak = Math.Max(members, await context.PeakMembers(clubId, today.Year, cancellationToken) ?? 0);

        var priceList = subscription is not null
            ? await context.BillingPriceLists.FirstOrDefaultAsync(p => p.Id == subscription.PriceListId, cancellationToken)
            : await context.BillingPriceLists.Where(p => p.ValidFrom <= today).OrderByDescending(p => p.ValidFrom).FirstOrDefaultAsync(cancellationToken);

        Dto.SubscriptionDto? subscriptionDto = null;
        if (subscription is not null)
        {
            subscriptionDto = BillingMapper.ToDto(subscription, today);
            // Next year: the prices valid then if the guarantee ends, the courts of today and the most members of this year
            var nextYearList = subscription.NeedsNewPriceList(today.Year + 1)
                ? await context.BillingPriceLists.Where(p => p.ValidFrom <= new DateOnly(today.Year + 1, 1, 1)).OrderByDescending(p => p.ValidFrom).FirstOrDefaultAsync(cancellationToken)
                : priceList;
            if (nextYearList is not null && subscription.Modules.Count >= 0)
                subscriptionDto.NextYear = BillingMapper.ToQuote(nextYearList, BillingCalculator.YearPrice(nextYearList, courts, peak, subscription.Modules));
        }

        return new Dto.ClubBillingDto
        {
            IsStripeConfigured = gateway.IsConfigured,
            ActiveModules = ClubModuleGrants.ActiveModules(grants, today).Select(m => (Dto.ClubModule)m).ToList(),
            HasBasis = ClubModuleGrants.HasBasis(grants, today),
            Today = today,
            Grants = grants.Select(g => BillingMapper.ToDto(g, today)).ToList(),
            Subscription = subscriptionDto,
            Invoices = invoices.Select(i => BillingMapper.ToDto(i, today)).ToList(),
            Courts = courts,
            RegisteredMembers = members,
            PeakMembersThisYear = peak,
            PriceList = priceList is null ? null : BillingMapper.ToDto(priceList, today, isInUse: false),
        };
    }
}

using Bookennis.Api.Business.Billing.Stripe;
using Bookennis.Api.Business.Clubs;
using Bookennis.Api.Data;
using Bookennis.Domain.Billing;
using Microsoft.EntityFrameworkCore;

namespace Bookennis.Api.Business.Billing;

/// <summary>What the nightly billing run (<see cref="ClubBillingJob"/>) works through, all clubs.</summary>
public record ClubBillingWork(List<int> ClubIds, List<int> SubscribedClubIds, List<int> PendingInvoiceIds, List<string> OpenStripeInvoiceIds, List<int> UnpaidInvoiceIds);

public record GetClubBillingWork : IQuery<ClubBillingWork>
{
    public class Handler(AppDbContext context, IStripeBillingGateway gateway) : IRequestHandler<GetClubBillingWork, ClubBillingWork>
    {
        public async Task<ClubBillingWork> Handle(GetClubBillingWork request, CancellationToken cancellationToken)
        {
            // A background job has no tenant: every club
            var clubIds = await context.Clubs.IgnoreQueryFilters().Select(c => c.Id).ToListAsync(cancellationToken);
            var subscribed = await context.ClubSubscriptions.IgnoreQueryFilters()
                .Where(s => s.Status == SubscriptionStatus.Active)
                .Select(s => s.ClubId)
                .ToListAsync(cancellationToken);

            if (!gateway.IsConfigured)
                return new ClubBillingWork(clubIds, subscribed, [], [], []);

            // Invoices whose job did not get through (Stripe was down, or the job ran before the invoice was saved)
            var pending = await context.ClubBillingInvoices.IgnoreQueryFilters()
                .Where(i => i.Status == BillingInvoiceStatus.Pending && i.TotalCents > 0)
                .Select(i => i.Id)
                .ToListAsync(cancellationToken);

            // A missed webhook only delays the status by a day; given-up invoices that paused modules too, so a late payment brings them back
            var open = await context.ClubBillingInvoices.IgnoreQueryFilters()
                .Where(i => (i.Status == BillingInvoiceStatus.Open || i.Status == BillingInvoiceStatus.Uncollectible && i.ModulesPausedOn != null) && i.StripeInvoiceId != null)
                .Select(i => i.StripeInvoiceId!)
                .ToListAsync(cancellationToken);

            // Open (and given up) invoices get their emails and may pause the modules
            var unpaid = await context.ClubBillingInvoices.IgnoreQueryFilters()
                .Where(i => (i.Status == BillingInvoiceStatus.Open || i.Status == BillingInvoiceStatus.Uncollectible) && i.TotalCents > 0)
                .Select(i => i.Id)
                .ToListAsync(cancellationToken);

            return new ClubBillingWork(clubIds, subscribed, pending, open, unpaid);
        }
    }
}

/// <summary>
/// The clubs whose subscription is renewed every year and whose new year is not billed yet, as far as the year of UTC tells (a club's own new
/// year may be some hours away; <see cref="RenewClubSubscription"/> checks it on the club's clock).
/// </summary>
public record GetClubSubscriptionsToRenew : IQuery<List<int>>
{
    public class Handler(AppDbContext context) : IRequestHandler<GetClubSubscriptionsToRenew, List<int>>
    {
        public Task<List<int>> Handle(GetClubSubscriptionsToRenew request, CancellationToken cancellationToken)
        {
            // A club up to 14 hours ahead of UTC is in the next year already
            var year = DateTimeOffset.UtcNow.AddHours(14).Year;
            return context.ClubSubscriptions.IgnoreQueryFilters()
                .Where(s => s.Status == SubscriptionStatus.Active && s.PaidYear < year && s.StartYear <= year)
                .Select(s => s.ClubId)
                .ToListAsync(cancellationToken);
        }
    }
}

/// <summary>Writes today's courts and registered members of a club (one row per day, written again when the job runs twice).</summary>
public record RecordClubUsage(int ClubId) : ICommand
{
    public class Handler(AppDbContext context) : IRequestHandler<RecordClubUsage>
    {
        public async Task<Unit> Handle(RecordClubUsage request, CancellationToken cancellationToken)
        {
            var today = (await context.GetClubRegion(request.ClubId, cancellationToken)).Today();
            var courts = await context.CountCourts(request.ClubId, cancellationToken);
            var members = await context.CountRegisteredMembers(request.ClubId, today, cancellationToken);

            var snapshot = await context.ClubUsageSnapshots.IgnoreQueryFilters().FirstOrDefaultAsync(s => s.ClubId == request.ClubId && s.Day == today, cancellationToken);
            if (snapshot is null)
                context.ClubUsageSnapshots.Add(new ClubUsageSnapshot(request.ClubId, today, courts, members));
            else
                snapshot.Update(courts, members);

            await context.SaveChangesAsync(cancellationToken);
            return default;
        }
    }
}

/// <summary>
/// Bills the new year of an active subscription once it has begun. A subscription that ran through the year before is billed for the
/// whole year: the courts of today, the most registered members of the year before (today's when there are no snapshots), plus the
/// members of the year before that were not paid for (from the day that year was billed from, for those months). One that lapsed
/// (cancelled, then resumed in a later year) is billed from today for the months left, like a start. The price list of the guarantee or
/// the one valid then. Does nothing when the year is billed. <paramref name="AfterLapse"/>: a cancelled subscription is resumed after the year
/// it paid for ended; it was not renewed then, so it is billed like a start even when the year before was paid.
/// </summary>
public record RenewClubSubscription(int ClubId, bool AfterLapse = false) : ICommand
{
    public class Handler(AppDbContext context, IMediator mediator) : IRequestHandler<RenewClubSubscription>
    {
        public async Task<Unit> Handle(RenewClubSubscription request, CancellationToken cancellationToken)
        {
            await context.LockSubscriptionRenewal(request.ClubId, cancellationToken);
            var region = await context.GetClubRegion(request.ClubId, cancellationToken);
            var today = region.Today();
            var year = today.Year;
            var subscription = await context.GetSubscription(request.ClubId, cancellationToken);
            if (subscription is null || !subscription.IsActive || subscription.PaidYear >= year || year < subscription.StartYear)
                return default;

            var previousList = await context.BillingPriceLists.SingleAsync(p => p.Id == subscription.PriceListId, cancellationToken);
            var priceList = previousList;
            if (subscription.NeedsNewPriceList(year))
            {
                priceList = await context.GetPriceListValidOn(new DateOnly(year, 1, 1), cancellationToken);
                subscription.UsePriceList(priceList, year);
            }

            // Continuous: the year before was paid (or the subscription starts this year, billed ahead). Otherwise it lapsed.
            var continuous = !request.AfterLapse
                             && (subscription.PaidYear == year - 1 || (subscription.PaidYear < subscription.StartYear && subscription.StartYear == year));
            var from = continuous ? new DateOnly(year, 1, 1) : today;
            var months = continuous ? 12 : BillingCalculator.MonthsLeft(today);

            var courts = await context.CountCourts(request.ClubId, cancellationToken);
            int members;
            BillingInvoiceComposer.MemberTopUp? topUp = null;
            if (continuous)
            {
                members = await context.PeakMembers(request.ClubId, year - 1, cancellationToken)
                          ?? await context.CountRegisteredMembers(request.ClubId, today, cancellationToken);

                // Only the part of the year before that was billed counts: a club that started in November pays nothing for the summer
                if (subscription.PaidYear == year - 1)
                {
                    var billedFrom = subscription.BilledFrom is { } day && day.Year == year - 1 ? day : new DateOnly(year - 1, 1, 1);
                    var peakBilled = await context.PeakMembers(request.ClubId, billedFrom, new DateOnly(year - 1, 12, 31), cancellationToken);
                    if (peakBilled is { } peak && peak > subscription.PaidMembers)
                    {
                        var discount = year - 1 == subscription.StartYear && subscription.FirstYearDiscount ? previousList.FirstYearDiscountPercent : 0;
                        topUp = new(year - 1, previousList, subscription.PaidCourts, subscription.PaidMembers, peak, subscription.Modules,
                            BillingCalculator.MonthsLeft(billedFrom), discount);
                    }
                }
            }
            else
            {
                members = await context.CountRegisteredMembers(request.ClubId, today, cancellationToken);
            }

            var lines = BillingInvoiceComposer.Year(subscription, priceList, year, months, courts, members, topUp);
            subscription.MarkBilled(year, courts, members, from);
            var invoice = await ClubBillingInvoicing.Issue(context, subscription, priceList, year, BillingInvoiceKind.Year, lines, today, from, region, cancellationToken);
            await context.SaveChangesAsync(cancellationToken);
            await mediator.Send(new SendClubBillingInvoice(invoice.Id), cancellationToken);
            return default;
        }
    }
}

/// <summary>
/// What an unpaid invoice needs today: the email that it is ready (when that did not go out yet), the pause of the booked modules
/// <see cref="ClubBillingInvoice.PauseGraceDays"/> days after the due date (unless a payment is on its way; with its own email), otherwise the
/// reminder that is due (<see cref="ClubBillingInvoice.DueReminder"/>). Each email goes out once: the invoice remembers the day.
/// </summary>
public record ProcessUnpaidClubBillingInvoice(int InvoiceId) : ICommand
{
    public class Handler(AppDbContext context, IBillingNotifier notifier) : IRequestHandler<ProcessUnpaidClubBillingInvoice>
    {
        public async Task<Unit> Handle(ProcessUnpaidClubBillingInvoice request, CancellationToken cancellationToken)
        {
            var invoice = await context.ClubBillingInvoices.IgnoreQueryFilters().FirstOrDefaultAsync(i => i.Id == request.InvoiceId, cancellationToken);
            if (invoice is null || invoice.IsSettled && invoice.Status != BillingInvoiceStatus.Uncollectible)
                return default;

            var today = (await context.GetClubRegion(invoice.ClubId, cancellationToken)).Today();
            if (invoice.NeedsReadyEmail)
            {
                await ClubBillingInvoicing.AnnounceIfReady(invoice, notifier, today, cancellationToken);
            }
            else
            {
                // Nothing to pause (no purchased module, or a free grant keeps them running): the reminders go on
                var paused = invoice.ShouldPauseModules(today) ? await ClubBillingInvoicing.PauseModules(context, invoice, today, cancellationToken) : [];
                if (paused.Count > 0)
                {
                    invoice.MarkReminderSent(today);
                    await notifier.ModulesPaused(invoice, paused, cancellationToken);
                }
                else if (invoice.DueReminder(today) is { } reminder)
                {
                    invoice.MarkReminderSent(today);
                    await notifier.InvoiceReminder(invoice, reminder, cancellationToken);
                }
            }

            await context.SaveChangesAsync(cancellationToken);
            return default;
        }
    }
}

/// <summary>
/// The nightly billing run (Vienna time): counts courts and registered members of every club (the snapshots the renewal reads), renews
/// the subscriptions whose new year has begun, sends invoices that did not reach Stripe yet and reads open ones again. Every club and
/// invoice runs in its own command (and transaction), so one failure does not stop the others. Last, the unpaid invoices get their emails
/// and pause the modules when they are overdue (<see cref="ProcessUnpaidClubBillingInvoice"/>), after the sync told whether they were paid.
/// </summary>
public class ClubBillingJob(IMediator mediator, ILogger<ClubBillingJob> logger)
{
    public const string JobId = "club-billing";
    public const string Schedule = "40 3 * * *";

    /// <summary>
    /// The purchased grants end on 31 December of the club's clock: the new year is billed (and its grants given) within minutes after the
    /// club's midnight, not at the nightly run, which comes hours later (a day later for a club in America), while the club would be locked.
    /// </summary>
    public const string RenewalJobId = "club-billing-renewals";
    public const string RenewalSchedule = "*/10 * * * *";

    public async Task Run()
    {
        var work = await mediator.Send(new GetClubBillingWork());
        foreach (var clubId in work.ClubIds)
            await Try(() => mediator.Send(new RecordClubUsage(clubId)), "usage", clubId);
        foreach (var clubId in work.SubscribedClubIds)
            await Try(() => mediator.Send(new RenewClubSubscription(clubId)), "renewal", clubId);
        foreach (var invoiceId in work.PendingInvoiceIds)
            await Try(() => mediator.Send(new SendClubBillingInvoice(invoiceId)), "sending of invoice", invoiceId);
        foreach (var stripeInvoiceId in work.OpenStripeInvoiceIds)
            await Try(() => mediator.Send(new SyncClubBillingInvoice(stripeInvoiceId)), "sync of " + stripeInvoiceId, 0);
        foreach (var invoiceId in work.UnpaidInvoiceIds)
            await Try(() => mediator.Send(new ProcessUnpaidClubBillingInvoice(invoiceId)), "reminders of invoice", invoiceId);
    }

    /// <summary>Renews the subscriptions whose new year has begun on the club's clock (<see cref="RenewalSchedule"/>).</summary>
    public async Task RunRenewals()
    {
        foreach (var clubId in await mediator.Send(new GetClubSubscriptionsToRenew()))
            await Try(() => mediator.Send(new RenewClubSubscription(clubId)), "renewal", clubId);
    }

    private async Task Try(Func<Task> action, string step, int id)
    {
        try
        {
            await action();
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            logger.LogError(e, "Billing {Step} failed ({Id}).", step, id);
        }
    }
}

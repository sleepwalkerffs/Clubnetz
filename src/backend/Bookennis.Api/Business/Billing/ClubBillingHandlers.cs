using Bookennis.Api.Business.Billing.Stripe;
using Bookennis.Api.Business.Clubs;
using Bookennis.Api.Data;
using Bookennis.Domain.Billing;
using Bookennis.Domain.Exceptions;
using Microsoft.EntityFrameworkCore;
using Dto = Bookennis.Shared.Controller.Billing;

namespace Bookennis.Api.Business.Billing;

/// <summary>The billing page of a club: modules, subscription, invoices.</summary>
public record GetClubBilling(int ClubId, bool IncludeEndedGrants = false) : IQuery<Dto.ClubBillingDto>
{
    public class Handler(AppDbContext context, IStripeBillingGateway gateway) : IRequestHandler<GetClubBilling, Dto.ClubBillingDto>
    {
        public Task<Dto.ClubBillingDto> Handle(GetClubBilling request, CancellationToken cancellationToken)
            => context.LoadClubBilling(gateway, request.ClubId, request.IncludeEndedGrants, cancellationToken);
    }
}

/// <summary>
/// What the club admin sees on My Club: whether the basis runs (and until when, for a trial) and the invoices that wait for the money
/// (open at Stripe, or given up), with whether they paused the modules.
/// </summary>
public record GetClubBillingStatus(int ClubId) : IQuery<Dto.ClubBillingStatusDto>
{
    public class Handler(AppDbContext context) : IRequestHandler<GetClubBillingStatus, Dto.ClubBillingStatusDto>
    {
        public async Task<Dto.ClubBillingStatusDto> Handle(GetClubBillingStatus request, CancellationToken cancellationToken)
        {
            var today = (await context.GetClubRegion(request.ClubId, cancellationToken)).Today();
            var basis = await context.ClubModuleGrants.IgnoreQueryFilters()
                .Where(g => g.ClubId == request.ClubId && g.Module == ClubModule.Basis && g.ValidFrom <= today && (g.ValidUntil == null || g.ValidUntil >= today))
                .ToListAsync(cancellationToken);
            var invoices = await context.ClubBillingInvoices.IgnoreQueryFilters()
                .Where(i => i.ClubId == request.ClubId && (i.Status == BillingInvoiceStatus.Open || i.Status == BillingInvoiceStatus.Uncollectible) && i.TotalCents > 0)
                .OrderBy(i => i.DueOn).ThenBy(i => i.Id)
                .ToListAsync(cancellationToken);

            return new Dto.ClubBillingStatusDto
            {
                HasBasis = basis.Count > 0,
                BasisUntil = basis.Count == 0 || basis.Any(g => g.ValidUntil is null) ? null : basis.Max(g => g.ValidUntil),
                IsTrial = basis.Count > 0 && basis.All(g => g.Source == ModuleGrantSource.Trial),
                OpenInvoices = invoices.Select(i => BillingMapper.ToDto(i, today) with { Lines = [] }).ToList(),
            };
        }
    }
}

/// <summary>
/// What a change would cost, without changing anything: starting a subscription (<see cref="Dto.BillingInvoiceKind.Year"/>),
/// adding modules or adding courts for the rest of the year.
/// </summary>
public record PreviewClubBilling(int ClubId, Dto.BillingPreviewModel Model) : IQuery<Dto.BillingPreviewDto>
{
    public class Handler(AppDbContext context) : IRequestHandler<PreviewClubBilling, Dto.BillingPreviewDto>
    {
        public async Task<Dto.BillingPreviewDto> Handle(PreviewClubBilling request, CancellationToken cancellationToken)
        {
            var region = await context.GetClubRegion(request.ClubId, cancellationToken);
            var today = region.Today();
            var modules = BillingMapper.ToModules(request.Model.Modules);
            List<BillingInvoiceLine> lines;
            BillingPriceList priceList;
            IReadOnlyList<ClubModule> resulting;
            int courtsBilled;
            int membersBilled;
            long? nextYearCents = null;

            // Nothing loaded here is saved: the subscription is read without tracking, so using its credit changes nothing
            var subscription = await context.ClubSubscriptions.IgnoreQueryFilters().AsNoTracking().FirstOrDefaultAsync(s => s.ClubId == request.ClubId, cancellationToken);
            switch (request.Model.Kind)
            {
                case Dto.BillingInvoiceKind.Year:
                {
                    if (subscription is not null)
                        throw new PreconditionException(BillingErrorCode.BillingSubscriptionExists, "The club has a subscription already.");
                    priceList = await context.GetPriceListValidOn(today, cancellationToken);
                    var draft = new ClubSubscription(request.ClubId, priceList, today.Year, BillingCalculator.Select(priceList, modules).Modules,
                        PlaceholderContact, discountPercent: 0, firstYearDiscountPercent: null);
                    var courts = await context.CountCourts(request.ClubId, cancellationToken);
                    var members = await context.CountRegisteredMembers(request.ClubId, today, cancellationToken);
                    lines = BillingInvoiceComposer.Year(draft, priceList, today.Year, BillingCalculator.MonthsLeft(today), courts, members, null);
                    resulting = draft.Modules;
                    courtsBilled = courts;
                    membersBilled = members;
                    // From January on: a whole year at the list price (the first year discount is only for this year)
                    var nextYearList = draft.NeedsNewPriceList(today.Year + 1)
                        ? await context.BillingPriceLists.Where(p => p.ValidFrom <= new DateOnly(today.Year + 1, 1, 1)).OrderByDescending(p => p.ValidFrom).FirstOrDefaultAsync(cancellationToken) ?? priceList
                        : priceList;
                    nextYearCents = BillingCalculator.YearPrice(nextYearList, courts, members, draft.Modules).ListPriceCents;
                    break;
                }
                case Dto.BillingInvoiceKind.Modules:
                {
                    subscription = EnsureActive(subscription);
                    await ClubBillingInvoicing.EnsureNoPausedInvoice(context, subscription.Id, cancellationToken);
                    priceList = await context.BillingPriceLists.SingleAsync(p => p.Id == subscription.PriceListId, cancellationToken);
                    var change = await ClubBillingChanges.ModulesToAdd(context, subscription, priceList, modules, today, cancellationToken);
                    lines = change.Charged.Count > 0 && subscription.CoversYear(today.Year)
                        ? BillingInvoiceComposer.AddedModules(subscription, priceList, today.Year, BillingCalculator.MonthsLeft(today), change.Charged)
                        : [];
                    resulting = change.Resulting;
                    courtsBilled = subscription.PaidCourts;
                    membersBilled = subscription.PaidMembers;
                    break;
                }
                case Dto.BillingInvoiceKind.Courts:
                {
                    subscription = EnsureActive(subscription);
                    await ClubBillingInvoicing.EnsureNoPausedInvoice(context, subscription.Id, cancellationToken);
                    priceList = await context.BillingPriceLists.SingleAsync(p => p.Id == subscription.PriceListId, cancellationToken);
                    BillingCalculator.EnsureCounts(subscription.PaidCourts + Math.Max(0, request.Model.Courts), subscription.PaidMembers);
                    if (request.Model.Courts < 1)
                        throw new PreconditionException(BillingErrorCode.BillingInvalidCourtCount, [BillingCalculator.MaxCourts.ToString()], "Invalid number of courts.");
                    lines = subscription.CoversYear(today.Year)
                        ? BillingInvoiceComposer.AddedCourts(subscription, priceList, today.Year, BillingCalculator.MonthsLeft(today), request.Model.Courts)
                        : [];
                    resulting = subscription.Modules;
                    courtsBilled = request.Model.Courts;
                    membersBilled = subscription.PaidMembers;
                    break;
                }
                default:
                    throw new PreconditionException(BillingErrorCode.BillingNothingToAdd, "Unknown change.");
            }

            return new Dto.BillingPreviewDto
            {
                Currency = priceList.Currency,
                Year = today.Year,
                Lines = lines.Select(BillingMapper.ToDto).ToList(),
                TotalCents = Math.Max(0, lines.Sum(l => l.AmountCents)),
                Modules = resulting.Select(m => (Dto.ClubModule)m).ToList(),
                PackageKeys = BillingCalculator.Select(priceList, resulting).Packages.Select(p => p.Key).ToList(),
                Courts = courtsBilled,
                Members = membersBilled,
                NextYearCents = nextYearCents,
                NextYear = today.Year + 1,
            };
        }

        private static readonly BillingContact PlaceholderContact = new("-", "-", "-", "-", "-", "AT", null);

        private static ClubSubscription EnsureActive(ClubSubscription? subscription)
            => subscription is { IsActive: true }
                ? subscription
                : throw new PreconditionException(BillingErrorCode.BillingNoSubscription, "The club has no active subscription.");
    }
}

/// <summary>
/// A club admin starts paying: the modules (packages may add some) for the courts and registered members of today, from today until
/// the end of the year with the first year discount. The modules are switched on right away; the invoice is payable within 14 days.
/// </summary>
public record StartClubSubscription(int ClubId, Dto.StartSubscriptionModel Model) : ICommand<Dto.ClubBillingDto>
{
    public class Handler(AppDbContext context, IStripeBillingGateway gateway, IMediator mediator) : IRequestHandler<StartClubSubscription, Dto.ClubBillingDto>
    {
        public async Task<Dto.ClubBillingDto> Handle(StartClubSubscription request, CancellationToken cancellationToken)
        {
            var today = (await context.GetClubRegion(request.ClubId, cancellationToken)).Today();
            await ClubBillingChanges.Start(context, mediator, request.ClubId, BillingMapper.ToModules(request.Model.Modules), BillingMapper.ToContact(request.Model.Contact),
                today.Year, discountPercent: 0, firstYearDiscountPercent: null, cancellationToken);
            return await context.LoadClubBilling(gateway, request.ClubId, false, cancellationToken);
        }
    }
}

public record UpdateBillingContact(int ClubId, Dto.BillingContactDto Contact, bool IncludeEndedGrants = false) : ICommand<Dto.ClubBillingDto>
{
    public class Handler(AppDbContext context, IStripeBillingGateway gateway) : IRequestHandler<UpdateBillingContact, Dto.ClubBillingDto>
    {
        public async Task<Dto.ClubBillingDto> Handle(UpdateBillingContact request, CancellationToken cancellationToken)
        {
            var subscription = await context.GetRequiredSubscription(request.ClubId, cancellationToken);
            subscription.SetContact(BillingMapper.ToContact(request.Contact));
            if (subscription.StripeCustomerId is { } customerId && gateway.IsConfigured)
            {
                var region = await context.GetClubRegion(request.ClubId, cancellationToken);
                await gateway.UpdateCustomer(customerId, SendClubBillingInvoice.ToCustomer(subscription, ClubBillingInvoicing.IsGerman(region)), cancellationToken);
            }

            await context.SaveChangesAsync(cancellationToken);
            return await context.LoadClubBilling(gateway, request.ClubId, request.IncludeEndedGrants, cancellationToken);
        }
    }
}

/// <summary>
/// Not renewed in January; the modules run until the end of the year paid for. <c>Resume</c> takes it back. A subscription that lapsed
/// (the year it paid for is over) is billed again right away when it is resumed, like a start, so the club is not locked until the nightly run.
/// </summary>
public record SetClubSubscriptionCancelled(int ClubId, bool Cancel, bool IncludeEndedGrants = false) : ICommand<Dto.ClubBillingDto>
{
    public class Handler(AppDbContext context, IStripeBillingGateway gateway, IMediator mediator) : IRequestHandler<SetClubSubscriptionCancelled, Dto.ClubBillingDto>
    {
        public async Task<Dto.ClubBillingDto> Handle(SetClubSubscriptionCancelled request, CancellationToken cancellationToken)
        {
            // Resuming may renew right away: the same lock as the renewal, taken first (before the subscription is saved), so the two never wait for each other
            await context.LockSubscriptionRenewal(request.ClubId, cancellationToken);
            var subscription = await context.GetRequiredSubscription(request.ClubId, cancellationToken);
            var today = (await context.GetClubRegion(request.ClubId, cancellationToken)).Today();

            // Not renewed when its year ended: the club was not billed (and had no purchased modules) since then
            var lapsed = !subscription.IsActive && subscription.PaidYear < today.Year && subscription.StartYear <= today.Year;
            if (request.Cancel)
                subscription.Cancel(DateTimeOffset.UtcNow);
            else
                subscription.Resume();
            await context.SaveChangesAsync(cancellationToken);

            // Does nothing while the current year is paid for (or the subscription starts later)
            if (!request.Cancel && lapsed)
                await mediator.Send(new RenewClubSubscription(request.ClubId, AfterLapse: true), cancellationToken);
            return await context.LoadClubBilling(gateway, request.ClubId, request.IncludeEndedGrants, cancellationToken);
        }
    }
}

/// <summary>
/// Books modules during the year: they are switched on right away and charged for the months that are left. A module that was taken off
/// for next year but is still paid for comes back without a charge.
/// </summary>
public record AddClubModules(int ClubId, Dto.AddModulesModel Model) : ICommand<Dto.ClubBillingDto>
{
    public class Handler(AppDbContext context, IStripeBillingGateway gateway, IMediator mediator) : IRequestHandler<AddClubModules, Dto.ClubBillingDto>
    {
        public async Task<Dto.ClubBillingDto> Handle(AddClubModules request, CancellationToken cancellationToken)
        {
            var region = await context.GetClubRegion(request.ClubId, cancellationToken);
            var today = region.Today();
            var subscription = await context.GetRequiredSubscription(request.ClubId, cancellationToken);
            if (!subscription.IsActive)
                throw new PreconditionException(BillingErrorCode.BillingNoSubscription, "The subscription is cancelled.");
            await ClubBillingInvoicing.EnsureNoPausedInvoice(context, subscription.Id, cancellationToken);

            var priceList = await context.BillingPriceLists.SingleAsync(p => p.Id == subscription.PriceListId, cancellationToken);
            var change = await ClubBillingChanges.ModulesToAdd(context, subscription, priceList, BillingMapper.ToModules(request.Model.Modules), today, cancellationToken);
            if (change.Resulting.Count == subscription.Modules.Count)
                throw new PreconditionException(BillingErrorCode.BillingNothingToAdd, "Every module asked for is booked already.");

            if (change.Charged.Count > 0 && subscription.CoversYear(today.Year))
            {
                var lines = BillingInvoiceComposer.AddedModules(subscription, priceList, today.Year, BillingCalculator.MonthsLeft(today), change.Charged);
                subscription.AddModules(change.Resulting);
                var invoice = await ClubBillingInvoicing.Issue(context, subscription, priceList, today.Year, BillingInvoiceKind.Modules, lines, today, today, region, cancellationToken);
                await context.SaveChangesAsync(cancellationToken);
                await mediator.Send(new SendClubBillingInvoice(invoice.Id), cancellationToken);
            }
            else
            {
                // Paid for already, or the subscription starts later (then the first invoice pays for them). A subscription whose paid year
                // is over and that was not billed again yet gets no grant: the renewal bills and grants the modules.
                subscription.AddModules(change.Resulting);
                if (subscription.CoversYear(today.Year))
                    await ClubBillingInvoicing.GrantPurchased(context, subscription, today, cancellationToken);
                else if (subscription.StartYear > today.Year)
                    await ClubBillingInvoicing.GrantPurchased(context, subscription, new DateOnly(subscription.StartYear, 1, 1), cancellationToken);
                await context.SaveChangesAsync(cancellationToken);
            }

            return await context.LoadClubBilling(gateway, request.ClubId, false, cancellationToken);
        }
    }
}

/// <summary>Takes a module off for next year. It stays until the end of the year paid for; nothing is refunded.</summary>
public record RemoveClubModule(int ClubId, Dto.ClubModule Module) : ICommand<Dto.ClubBillingDto>
{
    public class Handler(AppDbContext context, IStripeBillingGateway gateway) : IRequestHandler<RemoveClubModule, Dto.ClubBillingDto>
    {
        public async Task<Dto.ClubBillingDto> Handle(RemoveClubModule request, CancellationToken cancellationToken)
        {
            var subscription = await context.GetRequiredSubscription(request.ClubId, cancellationToken);
            subscription.RemoveModule((ClubModule)request.Module);
            await context.SaveChangesAsync(cancellationToken);
            return await context.LoadClubBilling(gateway, request.ClubId, false, cancellationToken);
        }
    }
}

/// <summary>Books more courts for the rest of the year (the court limit rises right away). Removing courts later gives nothing back.</summary>
public record AddClubCourts(int ClubId, int Courts) : ICommand<Dto.ClubBillingDto>
{
    public class Handler(AppDbContext context, IStripeBillingGateway gateway, IMediator mediator) : IRequestHandler<AddClubCourts, Dto.ClubBillingDto>
    {
        public async Task<Dto.ClubBillingDto> Handle(AddClubCourts request, CancellationToken cancellationToken)
        {
            var region = await context.GetClubRegion(request.ClubId, cancellationToken);
            var today = region.Today();
            var subscription = await context.GetRequiredSubscription(request.ClubId, cancellationToken);

            // A cancelled subscription still has the court limit until the end of the year paid for, so it can book courts until then
            if (!subscription.IsActive && !subscription.CoversYear(today.Year))
                throw new PreconditionException(BillingErrorCode.BillingNoSubscription, "The subscription is cancelled.");
            await ClubBillingInvoicing.EnsureNoPausedInvoice(context, subscription.Id, cancellationToken);

            var priceList = await context.BillingPriceLists.SingleAsync(p => p.Id == subscription.PriceListId, cancellationToken);
            if (subscription.CoversYear(today.Year))
            {
                var lines = BillingInvoiceComposer.AddedCourts(subscription, priceList, today.Year, BillingCalculator.MonthsLeft(today), request.Courts);
                subscription.AddCourts(request.Courts);
                var invoice = await ClubBillingInvoicing.Issue(context, subscription, priceList, today.Year, BillingInvoiceKind.Courts, lines, today, today, region, cancellationToken);
                await context.SaveChangesAsync(cancellationToken);
                await mediator.Send(new SendClubBillingInvoice(invoice.Id), cancellationToken);
            }
            else
            {
                subscription.AddCourts(request.Courts);
                await context.SaveChangesAsync(cancellationToken);
            }

            return await context.LoadClubBilling(gateway, request.ClubId, false, cancellationToken);
        }
    }
}

/// <summary>What starting and changing a subscription share.</summary>
public static class ClubBillingChanges
{
    /// <summary>
    /// <see cref="Resulting"/>: the modules of the subscription afterwards (the cheapest packages may add some);
    /// <see cref="Charged"/>: the new ones that are not paid for this year already.
    /// </summary>
    public record ModuleChange(IReadOnlyList<ClubModule> Resulting, IReadOnlyList<ClubModule> Charged);

    public static async Task<ModuleChange> ModulesToAdd(AppDbContext context, ClubSubscription subscription, BillingPriceList priceList,
        IReadOnlyList<ClubModule> wanted, DateOnly today, CancellationToken cancellationToken)
    {
        var resulting = BillingCalculator.Select(priceList, subscription.Modules.Concat(wanted)).Modules;
        var added = resulting.Except(subscription.Modules).ToList();

        // A module taken off for next year is still paid for until the end of the year
        var paidFor = await context.ClubModuleGrants.IgnoreQueryFilters()
            .Where(g => g.ClubId == subscription.ClubId && g.SubscriptionId == subscription.Id && g.Source == ModuleGrantSource.Purchased
                        && g.ValidFrom <= today && (g.ValidUntil == null || g.ValidUntil >= today))
            .Select(g => g.Module)
            .ToListAsync(cancellationToken);

        return new ModuleChange(resulting, added.Except(paidFor).ToList());
    }

    /// <summary>
    /// Starts the subscription of a club. A subscription that starts this year is billed right away for the months that are left; one that
    /// starts later is billed by the renewal in January of <paramref name="startYear"/>.
    /// </summary>
    public static async Task<ClubSubscription> Start(AppDbContext context, IMediator mediator, int clubId, IReadOnlyList<ClubModule> modules, BillingContact contact,
        int startYear, int discountPercent, int? firstYearDiscountPercent, CancellationToken cancellationToken)
    {
        var region = await context.GetClubRegion(clubId, cancellationToken);
        var today = region.Today();
        if (startYear < today.Year || startYear > today.Year + ClubSubscription.MaxYearsAhead)
            throw new PreconditionException(BillingErrorCode.BillingInvalidStartYear, "Invalid year to start.");

        if (await context.GetSubscription(clubId, cancellationToken) is not null)
            throw new PreconditionException(BillingErrorCode.BillingSubscriptionExists, "The club has a subscription already.");

        var priceList = await context.GetPriceListValidOn(startYear == today.Year ? today : new DateOnly(startYear, 1, 1), cancellationToken);
        var subscription = new ClubSubscription(clubId, priceList, startYear, BillingCalculator.Select(priceList, modules).Modules, contact, discountPercent, firstYearDiscountPercent);
        var courts = await context.CountCourts(clubId, cancellationToken);
        var members = await context.CountRegisteredMembers(clubId, today, cancellationToken);
        subscription.SetPaid(courts, members);
        context.ClubSubscriptions.Add(subscription);
        await context.SaveChangesAsync(cancellationToken);

        if (startYear == today.Year)
        {
            var lines = BillingInvoiceComposer.Year(subscription, priceList, startYear, BillingCalculator.MonthsLeft(today), courts, members, null);
            subscription.MarkBilled(startYear, courts, members, today);
            var invoice = await ClubBillingInvoicing.Issue(context, subscription, priceList, startYear, BillingInvoiceKind.Year, lines, today, today, region, cancellationToken);
            await context.SaveChangesAsync(cancellationToken);
            await mediator.Send(new SendClubBillingInvoice(invoice.Id), cancellationToken);
        }

        return subscription;
    }
}

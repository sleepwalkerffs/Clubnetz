using Bookennis.Api.Business.Billing.Stripe;
using Bookennis.Api.Business.Clubs;
using Bookennis.Api.Data;
using Bookennis.Domain.Billing;
using Bookennis.Domain.Clubs;
using Bookennis.Domain.Exceptions;
using Fusonic.Extensions.Common.Entities;
using Microsoft.EntityFrameworkCore;
using Dto = Bookennis.Shared.Controller.Billing;

namespace Bookennis.Api.Business.Billing;

/// <summary>Every version of the prices, newest first (admin panel).</summary>
public record GetBillingPriceLists : IQuery<List<Dto.PriceListDto>>
{
    public class Handler(AppDbContext context) : IRequestHandler<GetBillingPriceLists, List<Dto.PriceListDto>>
    {
        public async Task<List<Dto.PriceListDto>> Handle(GetBillingPriceLists request, CancellationToken cancellationToken)
        {
            var today = ClubTimeZone.Today(ClubTimeZone.Default);
            var priceLists = await context.BillingPriceLists.OrderByDescending(p => p.ValidFrom).ToListAsync(cancellationToken);
            var inUse = await BillingPriceLists.InUse(context, cancellationToken);
            var current = BillingPriceList.ValidOn(priceLists, today);
            return priceLists.Select(p => BillingMapper.ToDto(p, today, inUse.Contains(p.Id), p == current)).ToList();
        }
    }
}

/// <summary>A new version of the prices from a day on. New subscriptions and renewals after their guarantee take it.</summary>
public record CreateBillingPriceList(Dto.SavePriceListModel Model) : ICommand<Dto.PriceListDto>
{
    public class Handler(AppDbContext context) : IRequestHandler<CreateBillingPriceList, Dto.PriceListDto>
    {
        public async Task<Dto.PriceListDto> Handle(CreateBillingPriceList request, CancellationToken cancellationToken)
        {
            if (await context.BillingPriceLists.AnyAsync(p => p.ValidFrom == request.Model.ValidFrom, cancellationToken))
                throw new PreconditionException(BillingErrorCode.BillingPriceListDateTaken, "A price list starts on this day already.");

            var priceList = new BillingPriceList(request.Model.ValidFrom, BillingMapper.ToData(request.Model));
            context.BillingPriceLists.Add(priceList);
            await context.SaveChangesAsync(cancellationToken);
            return BillingMapper.ToDto(priceList, ClubTimeZone.Today(ClubTimeZone.Default), isInUse: false);
        }
    }
}

/// <summary>Changes a version nobody uses yet. A version that subscriptions or invoices use stays as it is (price guarantee).</summary>
public record UpdateBillingPriceList(int PriceListId, Dto.SavePriceListModel Model) : ICommand<Dto.PriceListDto>
{
    public class Handler(AppDbContext context) : IRequestHandler<UpdateBillingPriceList, Dto.PriceListDto>
    {
        public async Task<Dto.PriceListDto> Handle(UpdateBillingPriceList request, CancellationToken cancellationToken)
        {
            var priceList = await context.BillingPriceLists.FirstOrDefaultAsync(p => p.Id == request.PriceListId, cancellationToken)
                ?? throw new EntityNotFoundException(typeof(BillingPriceList));
            if ((await BillingPriceLists.InUse(context, cancellationToken)).Contains(priceList.Id))
                throw new PreconditionException(BillingErrorCode.BillingPriceListInUse, "The price list is in use.");
            if (await context.BillingPriceLists.AnyAsync(p => p.Id != priceList.Id && p.ValidFrom == request.Model.ValidFrom, cancellationToken))
                throw new PreconditionException(BillingErrorCode.BillingPriceListDateTaken, "A price list starts on this day already.");

            priceList.SetValidFrom(request.Model.ValidFrom);
            priceList.Update(BillingMapper.ToData(request.Model));
            await context.SaveChangesAsync(cancellationToken);
            return BillingMapper.ToDto(priceList, ClubTimeZone.Today(ClubTimeZone.Default), isInUse: false);
        }
    }
}

public record DeleteBillingPriceList(int PriceListId) : ICommand
{
    public class Handler(AppDbContext context) : IRequestHandler<DeleteBillingPriceList>
    {
        public async Task<Unit> Handle(DeleteBillingPriceList request, CancellationToken cancellationToken)
        {
            var priceList = await context.BillingPriceLists.FirstOrDefaultAsync(p => p.Id == request.PriceListId, cancellationToken)
                ?? throw new EntityNotFoundException(typeof(BillingPriceList));
            if ((await BillingPriceLists.InUse(context, cancellationToken)).Contains(priceList.Id))
                throw new PreconditionException(BillingErrorCode.BillingPriceListInUse, "The price list is in use.");

            context.BillingPriceLists.Remove(priceList);
            await context.SaveChangesAsync(cancellationToken);
            return default;
        }
    }
}

public static class BillingPriceLists
{
    public static async Task<HashSet<int>> InUse(AppDbContext context, CancellationToken cancellationToken)
    {
        var bySubscriptions = await context.ClubSubscriptions.IgnoreQueryFilters().Select(s => s.PriceListId).Distinct().ToListAsync(cancellationToken);
        var byInvoices = await context.ClubBillingInvoices.IgnoreQueryFilters().Select(i => i.PriceListId).Distinct().ToListAsync(cancellationToken);
        return bySubscriptions.Concat(byInvoices).ToHashSet();
    }
}

/// <summary>
/// The platform administrator gives modules or the basis for free (a test, a pilot, a founding club), with an optional last day. A module
/// is never given twice for the same days: a free grant that shares a day with another free grant of the module is refused (change the end
/// of that one instead), and one that shares a day with a purchase too (a gift starts after the paid period).
/// </summary>
public record GrantClubModules(int ClubId, Dto.GrantModulesModel Model, int UserId) : ICommand<Dto.ClubBillingDto>
{
    public class Handler(AppDbContext context, IStripeBillingGateway gateway) : IRequestHandler<GrantClubModules, Dto.ClubBillingDto>
    {
        public async Task<Dto.ClubBillingDto> Handle(GrantClubModules request, CancellationToken cancellationToken)
        {
            await EnsureClub(context, request.ClubId, cancellationToken);
            var modules = BillingMapper.ToGrantModules(request.Model.Modules);
            if (modules.Count == 0)
                throw new PreconditionException(BillingErrorCode.BillingNothingToAdd, "No module was chosen.");

            // Purchases only come from the subscription
            var source = (ModuleGrantSource)request.Model.Source is ModuleGrantSource.Founding or ModuleGrantSource.Legacy or ModuleGrantSource.Demo or ModuleGrantSource.Trial
                ? (ModuleGrantSource)request.Model.Source
                : ModuleGrantSource.Granted;

            var existing = await context.ClubModuleGrants.IgnoreQueryFilters()
                .Where(g => g.ClubId == request.ClubId && modules.Contains(g.Module))
                .ToListAsync(cancellationToken);
            foreach (var module in modules)
            {
                var grant = new ClubModuleGrant(request.ClubId, module, source, request.Model.ValidFrom, request.Model.ValidUntil, request.Model.Note, request.UserId);
                ClubModuleGrants.EnsureFreeGrantFits(existing, module, grant.ValidFrom, grant.ValidUntil);
                context.ClubModuleGrants.Add(grant);
            }

            await context.SaveChangesAsync(cancellationToken);
            return await context.LoadClubBilling(gateway, request.ClubId, includeEndedGrants: true, cancellationToken);
        }
    }

    internal static async Task EnsureClub(AppDbContext context, int clubId, CancellationToken cancellationToken)
    {
        if (!await context.Clubs.IgnoreQueryFilters().AnyAsync(c => c.Id == clubId, cancellationToken))
            throw new EntityNotFoundException(typeof(Club));
    }
}

/// <summary>
/// The platform administrator moves the last day of a free grant: longer (instead of granting the module again) or shorter, <c>null</c> = no
/// end, the day before its first day revokes it. It must not share a day with another grant of the module afterwards.
/// </summary>
public record ChangeClubModuleGrantEnd(int ClubId, int GrantId, DateOnly? ValidUntil) : ICommand<Dto.ClubBillingDto>
{
    public class Handler(AppDbContext context, IStripeBillingGateway gateway) : IRequestHandler<ChangeClubModuleGrantEnd, Dto.ClubBillingDto>
    {
        public async Task<Dto.ClubBillingDto> Handle(ChangeClubModuleGrantEnd request, CancellationToken cancellationToken)
        {
            var grant = await context.ClubModuleGrants.IgnoreQueryFilters().FirstOrDefaultAsync(g => g.Id == request.GrantId && g.ClubId == request.ClubId, cancellationToken)
                ?? throw new EntityNotFoundException(typeof(ClubModuleGrant));
            var oldUntil = grant.ValidUntil;
            grant.ChangeEnd(request.ValidUntil);

            // Only days the grant gains can collide with another grant: revoking or shortening it always fits
            if (ClubModuleGrants.AddedDays(grant.ValidFrom, oldUntil, grant.ValidUntil) is { } added)
            {
                var others = await context.ClubModuleGrants.IgnoreQueryFilters()
                    .Where(g => g.ClubId == request.ClubId && g.Module == grant.Module && g.Id != grant.Id)
                    .ToListAsync(cancellationToken);
                ClubModuleGrants.EnsureFreeGrantFits(others, grant.Module, added.From, added.Until, grant);
            }

            await context.SaveChangesAsync(cancellationToken);
            return await context.LoadClubBilling(gateway, request.ClubId, includeEndedGrants: true, cancellationToken);
        }
    }
}

/// <summary>Ends a grant: the club no longer has it from today on (unless another grant covers the module).</summary>
public record EndClubModuleGrant(int ClubId, int GrantId) : ICommand<Dto.ClubBillingDto>
{
    public class Handler(AppDbContext context, IStripeBillingGateway gateway) : IRequestHandler<EndClubModuleGrant, Dto.ClubBillingDto>
    {
        public async Task<Dto.ClubBillingDto> Handle(EndClubModuleGrant request, CancellationToken cancellationToken)
        {
            var grant = await context.ClubModuleGrants.IgnoreQueryFilters().FirstOrDefaultAsync(g => g.Id == request.GrantId && g.ClubId == request.ClubId, cancellationToken)
                ?? throw new EntityNotFoundException(typeof(ClubModuleGrant));
            var today = (await context.GetClubRegion(request.ClubId, cancellationToken)).Today();
            grant.End(today.AddDays(-1));
            await context.SaveChangesAsync(cancellationToken);
            return await context.LoadClubBilling(gateway, request.ClubId, includeEndedGrants: true, cancellationToken);
        }
    }
}

/// <summary>
/// The platform administrator starts billing a club, e.g. a founding club that pays from next year with a lasting discount and without
/// the first year discount.
/// </summary>
public record AdminStartClubSubscription(int ClubId, Dto.AdminStartSubscriptionModel Model) : ICommand<Dto.ClubBillingDto>
{
    public class Handler(AppDbContext context, IStripeBillingGateway gateway, IMediator mediator) : IRequestHandler<AdminStartClubSubscription, Dto.ClubBillingDto>
    {
        public async Task<Dto.ClubBillingDto> Handle(AdminStartClubSubscription request, CancellationToken cancellationToken)
        {
            await GrantClubModules.EnsureClub(context, request.ClubId, cancellationToken);
            var model = request.Model;
            await ClubBillingChanges.Start(context, mediator, request.ClubId, BillingMapper.ToModules(model.Modules), BillingMapper.ToContact(model.Contact),
                model.StartYear, model.DiscountPercent, model.FirstYearDiscount, cancellationToken);
            return await context.LoadClubBilling(gateway, request.ClubId, includeEndedGrants: true, cancellationToken);
        }
    }
}

/// <summary>Discount, first year discount, credit (e.g. for a recommendation), price guarantee and what was paid for.</summary>
public record UpdateClubSubscriptionTerms(int ClubId, Dto.UpdateSubscriptionTermsModel Model) : ICommand<Dto.ClubBillingDto>
{
    public class Handler(AppDbContext context, IStripeBillingGateway gateway) : IRequestHandler<UpdateClubSubscriptionTerms, Dto.ClubBillingDto>
    {
        public async Task<Dto.ClubBillingDto> Handle(UpdateClubSubscriptionTerms request, CancellationToken cancellationToken)
        {
            var subscription = await context.GetRequiredSubscription(request.ClubId, cancellationToken);
            var model = request.Model;
            subscription.SetTerms(model.DiscountPercent, model.FirstYearDiscount, model.CreditCents, model.GuaranteedUntilYear);
            subscription.SetPaid(model.PaidCourts, model.PaidMembers);
            await context.SaveChangesAsync(cancellationToken);
            return await context.LoadClubBilling(gateway, request.ClubId, includeEndedGrants: true, cancellationToken);
        }
    }
}

/// <summary>The money came outside Stripe (or Stripe is not used): the invoice is paid, Stripe stops reminding.</summary>
public record MarkClubBillingInvoicePaid(int ClubId, int InvoiceId) : ICommand<Dto.ClubBillingDto>
{
    public class Handler(AppDbContext context, IStripeBillingGateway gateway) : IRequestHandler<MarkClubBillingInvoicePaid, Dto.ClubBillingDto>
    {
        public async Task<Dto.ClubBillingDto> Handle(MarkClubBillingInvoicePaid request, CancellationToken cancellationToken)
        {
            var invoice = await ClubBillingInvoiceActions.Load(context, request.ClubId, request.InvoiceId, cancellationToken);
            var wasOpenAtStripe = invoice.Status is BillingInvoiceStatus.Open or BillingInvoiceStatus.Uncollectible && invoice.StripeInvoiceId is not null;
            invoice.MarkPaidOutsideStripe(DateTimeOffset.UtcNow);
            if (wasOpenAtStripe && gateway.IsConfigured)
                await gateway.MarkInvoicePaidOutOfBand(invoice.StripeInvoiceId!, cancellationToken);

            // Modules paused because of this invoice come back from today
            var today = (await context.GetClubRegion(request.ClubId, cancellationToken)).Today();
            await ClubBillingInvoicing.ResumeModulesIfPaid(context, invoice, today, cancellationToken);
            await context.SaveChangesAsync(cancellationToken);
            return await context.LoadClubBilling(gateway, request.ClubId, includeEndedGrants: true, cancellationToken);
        }
    }
}

/// <summary>
/// Takes an unpaid invoice back (also at Stripe) and gives back the credit it used. The modules it paid for are not ended: the
/// administrator ends grants separately. Voiding forgives the invoice: modules it had paused come back from today, like after a payment.
/// </summary>
public record VoidClubBillingInvoice(int ClubId, int InvoiceId) : ICommand<Dto.ClubBillingDto>
{
    public class Handler(AppDbContext context, IStripeBillingGateway gateway) : IRequestHandler<VoidClubBillingInvoice, Dto.ClubBillingDto>
    {
        public async Task<Dto.ClubBillingDto> Handle(VoidClubBillingInvoice request, CancellationToken cancellationToken)
        {
            var invoice = await ClubBillingInvoiceActions.Load(context, request.ClubId, request.InvoiceId, cancellationToken);
            var wasAtStripe = invoice.StripeInvoiceId is not null && invoice.Status is BillingInvoiceStatus.Open or BillingInvoiceStatus.Uncollectible;
            invoice.Void();

            // The credit the invoice used is the club's again (the courts and modules it added stay: they were ordered)
            var usedCredit = -invoice.Lines.Where(l => l.Kind == BillingLineKind.Credit).Sum(l => l.AmountCents);
            if (usedCredit > 0)
            {
                var subscription = await context.ClubSubscriptions.IgnoreQueryFilters().SingleAsync(s => s.Id == invoice.SubscriptionId, cancellationToken);
                subscription.ReturnCredit(usedCredit);
            }

            if (wasAtStripe && gateway.IsConfigured)
                await gateway.VoidInvoice(invoice.StripeInvoiceId!, cancellationToken);

            var today = (await context.GetClubRegion(request.ClubId, cancellationToken)).Today();
            await ClubBillingInvoicing.ResumeModulesIfPaid(context, invoice, today, cancellationToken);
            await context.SaveChangesAsync(cancellationToken);
            return await context.LoadClubBilling(gateway, request.ClubId, includeEndedGrants: true, cancellationToken);
        }
    }
}

/// <summary>Sends a pending invoice to Stripe again (e.g. after Stripe was configured or a call failed).</summary>
public record ResendClubBillingInvoice(int ClubId, int InvoiceId) : ICommand<Dto.ClubBillingDto>
{
    public class Handler(AppDbContext context, IStripeBillingGateway gateway, IMediator mediator) : IRequestHandler<ResendClubBillingInvoice, Dto.ClubBillingDto>
    {
        public async Task<Dto.ClubBillingDto> Handle(ResendClubBillingInvoice request, CancellationToken cancellationToken)
        {
            var invoice = await ClubBillingInvoiceActions.Load(context, request.ClubId, request.InvoiceId, cancellationToken);
            if (invoice.Status != BillingInvoiceStatus.Pending)
                throw new PreconditionException(BillingErrorCode.BillingInvoiceInvalidStatus, "Only a pending invoice can be sent.");
            if (gateway.IsConfigured && !await gateway.CanSendInvoices(cancellationToken))
                throw new PreconditionException(BillingErrorCode.BillingTaxRateNotInclusive, "The Stripe tax rate must be an active inclusive rate.");
            await mediator.Send(new SendClubBillingInvoice(invoice.Id), cancellationToken);
            return await context.LoadClubBilling(gateway, request.ClubId, includeEndedGrants: true, cancellationToken);
        }
    }
}

internal static class ClubBillingInvoiceActions
{
    internal static async Task<ClubBillingInvoice> Load(AppDbContext context, int clubId, int invoiceId, CancellationToken cancellationToken)
        => await context.ClubBillingInvoices.IgnoreQueryFilters().FirstOrDefaultAsync(i => i.Id == invoiceId && i.ClubId == clubId, cancellationToken)
           ?? throw new EntityNotFoundException(typeof(ClubBillingInvoice));
}

using System.Globalization;
using Bookennis.Api.Business.Billing.Stripe;
using Bookennis.Api.Business.Clubs;
using Bookennis.Api.Data;
using Bookennis.Domain.Billing;
using Bookennis.Domain.Memberships;
using Bookennis.Shared.Controller.Shared;
using Microsoft.EntityFrameworkCore;

namespace Bookennis.Api.Business.Billing;

/// <summary>The one place that makes an invoice of a subscription and gives the modules it pays for.</summary>
public static class ClubBillingInvoicing
{
    /// <summary>Invoices of clubs in German-speaking countries are in German.</summary>
    public static bool IsGerman(ClubRegion region) => region.Country is Domain.User.Country.Austria or Domain.User.Country.Germany or Domain.User.Country.Switzerland;

    /// <summary>
    /// Adds the invoice (saved by the caller, then sent with <see cref="SendClubBillingInvoice"/>) and makes the purchased grants of
    /// the subscription's modules run from <paramref name="from"/> until the end of the year paid for.
    /// </summary>
    public static async Task<ClubBillingInvoice> Issue(AppDbContext context, ClubSubscription subscription, BillingPriceList priceList, int year,
        BillingInvoiceKind kind, IReadOnlyList<BillingInvoiceLine> lines, DateOnly today, DateOnly from, ClubRegion region, CancellationToken cancellationToken)
    {
        var invoice = new ClubBillingInvoice(subscription.ClubId, subscription.Id, priceList.Id, year, kind, lines, priceList.Currency, today, IsGerman(region));
        context.ClubBillingInvoices.Add(invoice);
        await GrantPurchased(context, subscription, from, cancellationToken);
        return invoice;
    }

    /// <summary>
    /// The basis and every module of the subscription get a purchased grant from <paramref name="from"/> until <see cref="ClubSubscription.PaidUntil"/>:
    /// a grant of the subscription that runs until the day before (or longer) is extended, otherwise a new one starts. Legacy and trial grants
    /// of these modules end the day before. While an unpaid invoice keeps the booked modules paused (<see cref="PauseModules"/>), only the basis runs on.
    /// </summary>
    public static async Task GrantPurchased(AppDbContext context, ClubSubscription subscription, DateOnly from, CancellationToken cancellationToken)
    {
        var until = subscription.PaidUntil;
        if (until < from)
            return;

        var paused = await HasPausedModules(context, subscription.Id, cancellationToken);
        List<ClubModule> modules = paused ? [ClubModule.Basis] : [ClubModule.Basis, .. subscription.Modules];

        var grants = await context.ClubModuleGrants.IgnoreQueryFilters()
            .Where(g => g.ClubId == subscription.ClubId && g.Source == ModuleGrantSource.Purchased && g.SubscriptionId == subscription.Id)
            .ToListAsync(cancellationToken);

        foreach (var module in modules)
        {
            var running = grants.Where(g => g.Module == module && !g.IsRevoked && g.ValidFrom <= from && (g.ValidUntil is null || g.ValidUntil >= from.AddDays(-1)))
                .OrderByDescending(g => g.ValidUntil ?? DateOnly.MaxValue)
                .FirstOrDefault();
            if (running is not null)
            {
                if (running.ValidUntil is { } runningUntil && runningUntil < until)
                    running.ExtendUntil(until);
                continue;
            }

            context.ClubModuleGrants.Add(new ClubModuleGrant(subscription.ClubId, module, ModuleGrantSource.Purchased, from, until, null, null, subscription.Id));
        }

        // What the club had before modules existed (or tried for free) is paid for from now on: the free grant ends where the purchased one starts
        var replaced = await context.ClubModuleGrants.IgnoreQueryFilters()
            .Where(g => g.ClubId == subscription.ClubId && (g.Source == ModuleGrantSource.Legacy || g.Source == ModuleGrantSource.Trial)
                        && modules.Contains(g.Module) && (g.ValidUntil == null || g.ValidUntil >= from))
            .ToListAsync(cancellationToken);
        foreach (var grant in replaced)
            grant.End(from.AddDays(-1));
    }

    /// <summary>
    /// More modules or courts are not booked while an unpaid invoice keeps the booked modules paused: the new invoice would buy nothing
    /// (only the basis is granted then). The error names the invoice to pay first.
    /// </summary>
    public static async Task EnsureNoPausedInvoice(AppDbContext context, int subscriptionId, CancellationToken cancellationToken)
    {
        var paused = await context.ClubBillingInvoices.IgnoreQueryFilters()
            .Where(i => i.SubscriptionId == subscriptionId && i.ModulesPausedOn != null
                        && (i.Status == BillingInvoiceStatus.Pending || i.Status == BillingInvoiceStatus.Open || i.Status == BillingInvoiceStatus.Uncollectible))
            .OrderBy(i => i.DueOn)
            .Select(i => new { i.Year, i.Number })
            .FirstOrDefaultAsync(cancellationToken);
        if (paused is not null)
            throw new Domain.Exceptions.PreconditionException(BillingErrorCode.BillingPausedInvoiceUnpaid,
                [paused.Year.ToString(System.Globalization.CultureInfo.InvariantCulture), paused.Number ?? ""], "Pay the open invoice first.");
    }

    /// <summary>An unpaid invoice of the subscription keeps its booked modules paused.</summary>
    public static Task<bool> HasPausedModules(AppDbContext context, int subscriptionId, CancellationToken cancellationToken)
        => context.ClubBillingInvoices.IgnoreQueryFilters()
            .AnyAsync(i => i.SubscriptionId == subscriptionId && i.ModulesPausedOn != null
                           && (i.Status == BillingInvoiceStatus.Pending || i.Status == BillingInvoiceStatus.Open || i.Status == BillingInvoiceStatus.Uncollectible),
                cancellationToken);

    /// <summary>
    /// The invoice was not paid: the purchased grants of the subscription's modules (never the basis) end on its due date, also the ones
    /// that would start later. Returns the modules that were active then (for the email). The basis stays, so the club keeps booking.
    /// </summary>
    public static async Task<List<ClubModule>> PauseModules(AppDbContext context, ClubBillingInvoice invoice, DateOnly today, CancellationToken cancellationToken)
    {
        var dueOn = invoice.DueOn;
        var grants = await context.ClubModuleGrants.IgnoreQueryFilters()
            .Where(g => g.ClubId == invoice.ClubId && g.SubscriptionId == invoice.SubscriptionId && g.Source == ModuleGrantSource.Purchased
                        && g.Module != ClubModule.Basis && (g.ValidUntil == null || g.ValidUntil > dueOn))
            .ToListAsync(cancellationToken);
        if (grants.Count == 0)
            return [];

        var activeBefore = grants.Where(g => !g.IsRevoked && g.IsActiveOn(today)).Select(g => g.Module).ToHashSet();
        foreach (var grant in grants)
            grant.End(dueOn);
        invoice.MarkModulesPaused(today);

        // A module that a free grant keeps running is not paused for the club (the email does not list it)
        var stillRunning = await context.ClubModuleGrants.IgnoreQueryFilters()
            .Where(g => g.ClubId == invoice.ClubId && g.Source != ModuleGrantSource.Purchased && g.ValidFrom <= today && (g.ValidUntil == null || g.ValidUntil >= today))
            .Select(g => g.Module)
            .ToListAsync(cancellationToken);
        return ClubModules.Normalize(activeBefore.Where(m => !stillRunning.Contains(m)));
    }

    /// <summary>
    /// A paid invoice that had paused the modules brings them back from <paramref name="today"/> (the day of the payment) until the end of
    /// the year paid for, unless another unpaid invoice still keeps them paused. Saves the invoice first.
    /// </summary>
    public static async Task ResumeModulesIfPaid(AppDbContext context, ClubBillingInvoice invoice, DateOnly today, CancellationToken cancellationToken)
    {
        if (invoice.ModulesPausedOn is null || invoice.Status is not (BillingInvoiceStatus.Paid or BillingInvoiceStatus.Void))
            return;

        await context.SaveChangesAsync(cancellationToken);
        var subscription = await context.ClubSubscriptions.IgnoreQueryFilters().SingleAsync(s => s.Id == invoice.SubscriptionId, cancellationToken);
        await GrantPurchased(context, subscription, today, cancellationToken);
    }

    /// <summary>
    /// Tells the billing contact and the club admins that the invoice is ready to pay, once (when it is open at Stripe with its page).
    /// Saved by the caller.
    /// </summary>
    public static async Task AnnounceIfReady(ClubBillingInvoice invoice, IBillingNotifier notifier, DateOnly today, CancellationToken cancellationToken)
    {
        if (!invoice.NeedsReadyEmail)
            return;
        invoice.MarkReadyEmailSent(DateTimeOffset.UtcNow, today);
        await notifier.InvoiceReady(invoice, cancellationToken);
    }
}

/// <summary>The texts of the lines at Stripe, in the language of the invoice and with the club's word for courts.</summary>
public static class BillingInvoiceTexts
{
    public static string Description(ClubBillingInvoice invoice) => invoice.German
        ? $"Clubnetz {invoice.Year}"
        : $"Clubnetz {invoice.Year}";

    public static List<StripeBillingInvoiceLine> Lines(ClubBillingInvoice invoice, BillingPriceList priceList, CourtTerm term)
    {
        var culture = CultureInfo.GetCultureInfo(invoice.German ? "de-AT" : "en-AT");
        var german = invoice.German;
        string Money(long cents) => (cents / 100m).ToString("N2", culture) + " " + invoice.Currency.ToUpperInvariant();
        string Courts(int n) => german
            ? (term == CourtTerm.Table ? (n == 1 ? "Tisch" : "Tische") : (n == 1 ? "Platz" : "Plätze"))
            : (term == CourtTerm.Table ? (n == 1 ? "table" : "tables") : (n == 1 ? "court" : "courts"));
        string What(BillingInvoiceLine line, bool withBasis = true)
        {
            var names = withBasis ? new List<string> { "Basis" } : [];
            var packageKeys = line.PackageKeys ?? [];
            var packages = priceList.Packages.Where(p => packageKeys.Contains(p.Key)).ToList();
            names.AddRange(packages.Select(p => german ? p.NameDe : p.NameEn));
            var inPackages = packages.SelectMany(p => p.Modules).ToHashSet();
            names.AddRange((line.Modules ?? []).Where(m => !inPackages.Contains(m)).Select(m => ModuleName(m, german)));
            return string.Join(", ", names);
        }

        // "1–3" or "4": the courts of a tier line
        static string CourtRange(BillingInvoiceLine line) => line.FromCourt is { } from
            ? (line.Quantity == 1 ? $"{from}" : $"{from}–{from + line.Quantity - 1}")
            : "";

        return invoice.Lines.Select(line => new StripeBillingInvoiceLine(line.Kind switch
        {
            BillingLineKind.License => german ? $"Lizenz Clubnetz ({invoice.Year})" : $"Clubnetz license ({invoice.Year})",
            // "Basis, Plätze 4–6: 3 Plätze × 49,00 EUR (2027)"
            BillingLineKind.Courts => $"Basis, {Courts(line.Quantity)} {CourtRange(line)}: {line.Quantity} {Courts(line.Quantity)} × {Money(line.UnitCents)} ({invoice.Year})",
            BillingLineKind.Modules => $"{What(line, withBasis: false)}: {line.Quantity} {Courts(line.Quantity)} × {Money(line.UnitCents)} ({invoice.Year})",
            BillingLineKind.Members => german
                ? $"{line.Quantity} registrierte Mitglieder × {Money(line.UnitCents)}"
                : $"{line.Quantity} registered members × {Money(line.UnitCents)}",
            BillingLineKind.PartOfYear => german ? $"Nur {line.Months} von 12 Monaten" : $"Only {line.Months} of 12 months",
            BillingLineKind.FirstYearDiscount => german ? $"Rabatt im ersten Jahr −{line.Percent} %" : $"First year discount −{line.Percent}%",
            BillingLineKind.ClubDiscount => german ? $"Rabatt −{line.Percent} %" : $"Discount −{line.Percent}%",
            BillingLineKind.Credit => german ? "Guthaben" : "Credit",
            BillingLineKind.AddedModules => german
                ? $"Dazugebucht: {string.Join(", ", (line.Modules ?? []).Select(m => ModuleName(m, true)))}, {line.Quantity} {Courts(line.Quantity)}, {line.Months} von 12 Monaten"
                : $"Added: {string.Join(", ", (line.Modules ?? []).Select(m => ModuleName(m, false)))}, {line.Quantity} {Courts(line.Quantity)}, {line.Months} of 12 months",
            BillingLineKind.AddedCourts => german
                ? $"{line.Quantity} {Courts(line.Quantity)} dazugebucht ({What(line)}), {Money(line.UnitCents)} im Jahr, {line.Months} von 12 Monaten"
                : $"{line.Quantity} more {Courts(line.Quantity)} ({What(line)}), {Money(line.UnitCents)} a year, {line.Months} of 12 months",
            BillingLineKind.AddedMembers => german
                ? $"{line.Quantity} Mitglieder mehr als bezahlt im Jahr {line.Year}"
                : $"{line.Quantity} more members than paid for in {line.Year}",
            _ => "",
        }, line.AmountCents)).ToList();
    }

    public static string ModuleName(ClubModule module, bool german) => module switch
    {
        ClubModule.Statistics => german ? "Statistiken" : "Statistics",
        ClubModule.SubscriptionPlanner => german ? "Abo-Planer" : "Subscription planner",
        ClubModule.Clubhouse => german ? "Clubheim & Rechnungen" : "Clubhouse & tabs",
        ClubModule.MemberManagement => german ? "Mitgliederverwaltung" : "Member management",
        ClubModule.OnlinePayments => german ? "Online bezahlen" : "Online payments",
        ClubModule.Accounting => german ? "Buchhaltung" : "Accounting",
        ClubModule.Basis => "Basis",
        _ => module.ToString(),
    };
}

/// <summary>
/// Sends an invoice to Stripe (customer, draft, lines, finalize, email). Runs as a background job, retried by Hangfire; a retry continues
/// with the draft of the attempt before. Nothing happens while billing is not configured (the invoice stays pending) or when there is
/// nothing to pay.
/// </summary>
public record SendClubBillingInvoice(int InvoiceId) : ICommand
{
    [OutOfBand]
    public class Handler(AppDbContext context, IStripeBillingGateway gateway, IBillingNotifier notifier) : IRequestHandler<SendClubBillingInvoice>
    {
        public async Task<Unit> Handle(SendClubBillingInvoice request, CancellationToken cancellationToken)
        {
            // The prices include VAT: with an exclusive tax rate Stripe would add VAT on top, so the invoice stays pending until the rate is replaced
            if (!gateway.IsConfigured || !await gateway.CanSendInvoices(cancellationToken))
                return default;

            var invoice = await context.ClubBillingInvoices.IgnoreQueryFilters().FirstOrDefaultAsync(i => i.Id == request.InvoiceId, cancellationToken);
            if (invoice is null || invoice.Status != BillingInvoiceStatus.Pending || invoice.TotalCents <= 0)
                return default;

            var subscription = await context.ClubSubscriptions.IgnoreQueryFilters().SingleAsync(s => s.Id == invoice.SubscriptionId, cancellationToken);
            var priceList = await context.BillingPriceLists.SingleAsync(p => p.Id == invoice.PriceListId, cancellationToken);
            var region = await context.GetClubRegion(invoice.ClubId, cancellationToken);

            var customer = ToCustomer(subscription, invoice.German);
            if (subscription.StripeCustomerId is null)
            {
                subscription.SetStripeCustomer(await gateway.CreateCustomer(customer, cancellationToken));
                await context.SaveChangesAsync(cancellationToken);
            }

            var data = new StripeBillingInvoiceData(invoice.Id, invoice.ClubId, BillingInvoiceTexts.Description(invoice),
                BillingInvoiceTexts.Lines(invoice, priceList, region.Term), invoice.Currency, ClubBillingInvoice.PaymentTermDays);

            var sent = await gateway.SendInvoice(subscription.StripeCustomerId!, data, invoice.StripeInvoiceId, async draftId =>
            {
                // Saved with the rest of the attempt; when the attempt fails, the next one finds the draft at Stripe by its metadata
                invoice.AttachStripe(draftId, null, null, null);
                await context.SaveChangesAsync(cancellationToken);
            }, cancellationToken);

            invoice.AttachStripe(sent.Id, sent.Number, sent.HostedUrl, sent.PdfUrl);
            invoice.ApplyStripeStatus(sent.ToStatus(), DateTimeOffset.UtcNow);
            await ClubBillingInvoicing.AnnounceIfReady(invoice, notifier, region.Today(), cancellationToken);
            await context.SaveChangesAsync(cancellationToken);
            return default;
        }
    }

    public static StripeBillingCustomer ToCustomer(ClubSubscription subscription, bool german) => new(subscription.ClubId, subscription.Contact.Name,
        subscription.Contact.Email, subscription.Contact.Street, subscription.Contact.ZipCode, subscription.Contact.City, subscription.Contact.CountryCode, german);
}

/// <summary>
/// Reads an invoice again from Stripe and takes over its status (paid, void, uncollectible), its links and whether a payment is on its way.
/// An invoice that became open is announced; a paid one brings back the modules it had paused.
/// </summary>
public record SyncClubBillingInvoice(string StripeInvoiceId) : ICommand
{
    [OutOfBand]
    public class Handler(AppDbContext context, IStripeBillingGateway gateway, IBillingNotifier notifier) : IRequestHandler<SyncClubBillingInvoice>
    {
        public async Task<Unit> Handle(SyncClubBillingInvoice request, CancellationToken cancellationToken)
        {
            if (!gateway.IsConfigured)
                return default;

            var invoice = await context.ClubBillingInvoices.IgnoreQueryFilters().FirstOrDefaultAsync(i => i.StripeInvoiceId == request.StripeInvoiceId, cancellationToken);
            if (invoice is null)
                return default;

            var stripeInvoice = await gateway.GetInvoice(request.StripeInvoiceId, cancellationToken);
            if (stripeInvoice is null)
                return default;

            var today = (await context.GetClubRegion(invoice.ClubId, cancellationToken)).Today();
            invoice.AttachStripe(stripeInvoice.Id, stripeInvoice.Number, stripeInvoice.HostedUrl, stripeInvoice.PdfUrl);
            invoice.ApplyStripeStatus(stripeInvoice.ToStatus(), DateTimeOffset.UtcNow);
            invoice.SetPaymentProcessing(stripeInvoice.PaymentProcessing);
            await ClubBillingInvoicing.AnnounceIfReady(invoice, notifier, today, cancellationToken);
            await ClubBillingInvoicing.ResumeModulesIfPaid(context, invoice, today, cancellationToken);
            await context.SaveChangesAsync(cancellationToken);
            return default;
        }
    }
}

/// <summary>
/// Takes a request to the billing webhook (events of the platform account itself): verifies it, remembers the event and lets
/// <see cref="SyncClubBillingInvoice"/> read the invoice again from Stripe. Events of connected accounts and other types are ignored.
/// </summary>
public record ReceiveBillingWebhook(string Payload, string? SignatureHeader) : ICommand
{
    public static readonly IReadOnlyCollection<string> HandledTypes =
    [
        "invoice.finalized", "invoice.sent", "invoice.paid", "invoice.payment_succeeded", "invoice.payment_failed", "invoice.voided",
        "invoice.marked_uncollectible", "invoice.updated",
    ];

    public class Handler(AppDbContext context, IStripeBillingGateway gateway, IMediator mediator) : IRequestHandler<ReceiveBillingWebhook>
    {
        public async Task<Unit> Handle(ReceiveBillingWebhook request, CancellationToken cancellationToken)
        {
            var stripeEvent = gateway.ParseWebhookEvent(request.Payload, request.SignatureHeader);
            if (stripeEvent.AccountId is not null || !HandledTypes.Contains(stripeEvent.Type)
                || stripeEvent.Id.Length > StripeWebhookEvent.MaxIdLength || stripeEvent.Type.Length > StripeWebhookEvent.MaxTypeLength
                || stripeEvent.ObjectId.Length > StripeWebhookEvent.MaxIdLength)
            {
                return default;
            }

            if (await context.StripeWebhookEvents.AnyAsync(e => e.EventId == stripeEvent.Id, cancellationToken))
                return default;

            var entry = new StripeWebhookEvent(stripeEvent.Id, stripeEvent.Type, null, stripeEvent.ObjectId, DateTimeOffset.UtcNow);
            context.StripeWebhookEvents.Add(entry);
            try
            {
                await context.SaveChangesAsync(cancellationToken);
            }
            catch (DbUpdateException e) when (e.InnerException is Npgsql.PostgresException { SqlState: Npgsql.PostgresErrorCodes.UniqueViolation })
            {
                return default;
            }

            await mediator.Send(new SyncClubBillingInvoice(stripeEvent.ObjectId), cancellationToken);
            entry.MarkProcessed(DateTimeOffset.UtcNow);
            await context.SaveChangesAsync(cancellationToken);
            return default;
        }
    }
}

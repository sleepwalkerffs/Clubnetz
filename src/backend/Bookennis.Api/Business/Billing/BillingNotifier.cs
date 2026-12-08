using System.Globalization;
using System.Resources;
using Bookennis.Api.Business.Clubs;
using Bookennis.Api.Config;
using Bookennis.Api.Data;
using Bookennis.Api.Infrastructure;
using Bookennis.Domain.Billing;
using Bookennis.Domain.Members;
using Bookennis.Domain.User;
using Bookennis.Shared.Utils;
using Fusonic.Extensions.Email;
using Microsoft.EntityFrameworkCore;

namespace Bookennis.Api.Business.Billing;

/// <summary>
/// The emails of the platform to a club about its invoices. They go to the billing contact of the subscription and to the club admins
/// (each address once), always: they are about money and have no notification preference. Platform emails, not club emails (the club can't
/// change them). Stripe emails the invoice too in live mode, but not in test mode, and a reminder from Clubnetz is what a club admin knows.
/// </summary>
public interface IBillingNotifier
{
    /// <summary>The invoice is open at Stripe: amount, due date, a button to Stripe's page to pay it.</summary>
    Task InvoiceReady(ClubBillingInvoice invoice, CancellationToken cancellationToken);

    /// <summary>Before the due date, on it and every week after it while the invoice is open.</summary>
    Task InvoiceReminder(ClubBillingInvoice invoice, BillingReminderKind kind, CancellationToken cancellationToken);

    /// <summary>The invoice was not paid: the booked modules are paused until it is.</summary>
    Task ModulesPaused(ClubBillingInvoice invoice, IReadOnlyList<ClubModule> modules, CancellationToken cancellationToken);
}

/// <summary>Everything a billing email shows; the texts are formatted by <see cref="BillingNotifier"/> in the language of the recipient.</summary>
[EmailView("Emails/BillingEmail")]
public record BillingEmailViewModel(
    string Title,
    string Emoji,
    string Greeting,
    IReadOnlyList<string> Paragraphs,
    string? ButtonText,
    string? ButtonUrl,
    IReadOnlyList<string> Notes,
    string AppUrl,
    string AppLinkText)
{
    // Hangfire stores the email as JSON (Newtonsoft) and reads it back in the background job: a list made with a collection expression
    // ([a, b]) is a type of the compiler that can't be read back, so the job failed. Plain lists can.
    public IReadOnlyList<string> Paragraphs { get; init; } = Paragraphs.ToList();
    public IReadOnlyList<string> Notes { get; init; } = Notes.ToList();
}

public class BillingNotifier(AppDbContext context, IMediator mediator, AppSettings appSettings) : IBillingNotifier
{
    private static readonly ResourceManager Texts = new("Bookennis.Api.Resources.Localization.BillingEmails", typeof(BillingNotifier).Assembly);

    /// <summary>A recipient of the billing emails.</summary>
    public record Recipient(string Email, string Name, Language Language);

    public Task InvoiceReady(ClubBillingInvoice invoice, CancellationToken cancellationToken)
        => Send(invoice, "Ready", "🧾", withPayButton: true, (texts, facts) =>
        [
            texts.Get("Ready_Text", facts.Invoice, facts.Club, facts.Amount, facts.DueOn),
        ], (texts, _) => [texts.Get("PaymentMethods")], cancellationToken);

    public Task InvoiceReminder(ClubBillingInvoice invoice, BillingReminderKind kind, CancellationToken cancellationToken)
        => Send(invoice, kind.ToString(), kind == BillingReminderKind.Overdue ? "⚠️" : "⏰", withPayButton: true, (texts, facts) =>
        [
            texts.Get($"{kind}_Text", facts.Invoice, facts.Club, facts.Amount, facts.DueOn),
            .. kind == BillingReminderKind.Overdue
                ? [texts.Get(invoice.HasPausedModules ? "Overdue_Paused" : "Overdue_WillPause")]
                : Array.Empty<string>(),
        ], (texts, _) => [texts.Get("AlreadyPaid")], cancellationToken);

    public Task ModulesPaused(ClubBillingInvoice invoice, IReadOnlyList<ClubModule> modules, CancellationToken cancellationToken)
        => Send(invoice, "Paused", "⏸️", withPayButton: true, (texts, facts) =>
        [
            texts.Get("Paused_Text", facts.Invoice, facts.Club, facts.Amount, facts.DueOn),
            texts.Get("Paused_Modules", string.Join(", ", modules.Select(m => BillingInvoiceTexts.ModuleName(m, texts.German)))),
            texts.Get("Paused_DataStays"),
        ], (texts, _) => [texts.Get("AlreadyPaid")], cancellationToken);

    /// <summary>The billing contact (in the language of the invoice) and the club admins (in theirs), each address once.</summary>
    public async Task<List<Recipient>> Recipients(ClubBillingInvoice invoice, CancellationToken cancellationToken)
    {
        var recipients = new List<Recipient>();
        var contact = await context.ClubSubscriptions.IgnoreQueryFilters()
            .Where(s => s.Id == invoice.SubscriptionId && s.ClubId == invoice.ClubId)
            .Select(s => new { s.Contact.Email, s.Contact.Name })
            .FirstOrDefaultAsync(cancellationToken);
        if (contact is not null && !string.IsNullOrWhiteSpace(contact.Email))
            recipients.Add(new Recipient(contact.Email, contact.Name, invoice.German ? Language.German : Language.English));

        // Query filters are ignored because the job and Stripe's webhook run outside of a request of the club; the club is filtered explicitly
        var admins = await (
            from member in context.ClubMembers.IgnoreQueryFilters()
            join user in context.Users on member.UserId equals user.Id
            where member.ClubId == invoice.ClubId && member.MemberType == MemberType.ClubMember && user.Email != null
                  && member.UserRoles.Contains(MemberRole.Admin)
            orderby member.Id
            select new { user.Email, user.FirstName, user.LastName, user.Language }
        ).ToListAsync(cancellationToken);
        recipients.AddRange(admins.Select(a => new Recipient(a.Email!, $"{a.FirstName} {a.LastName}".Trim(), a.Language)));

        return recipients.DistinctBy(r => r.Email.Trim().ToLowerInvariant()).ToList();
    }

    private sealed record Facts(string Invoice, string Club, string Amount, string DueOn);

    private async Task Send(ClubBillingInvoice invoice, string kind, string emoji, bool withPayButton,
        Func<LocalTexts, Facts, IReadOnlyList<string>> paragraphs, Func<LocalTexts, Facts, IReadOnlyList<string>> notes, CancellationToken cancellationToken)
    {
        // A club a platform administrator deactivated gets no billing emails: its admins can't open the billing page they link to.
        // The invoices themselves go on (support settles them with the club, e.g. cancels at Stripe).
        var clubName = await context.Clubs.IgnoreQueryFilters().Where(c => c.Id == invoice.ClubId && c.DeactivatedAt == null).Select(c => c.Name).FirstOrDefaultAsync(cancellationToken);
        if (clubName is null)
            return;

        var region = await context.GetClubRegion(invoice.ClubId, cancellationToken);
        var appUrl = $"{appSettings.AppUri.AbsoluteUri.TrimEnd('/')}/clubs/{invoice.ClubId}/billing";

        foreach (var recipient in await Recipients(invoice, cancellationToken))
        {
            var culture = recipient.Language.ToCultureInfo(region);
            var texts = new LocalTexts(culture, recipient.Language == Language.German);
            var facts = new Facts(
                invoice.Number ?? invoice.Year.ToString(CultureInfo.InvariantCulture),
                clubName,
                RegionalCulture.Of(culture).Money(invoice.TotalCents, invoice.Currency),
                invoice.DueOn.ToString("d", culture));
            var subject = texts.Get($"{kind}_Subject", invoice.Year, facts.Amount, facts.DueOn, clubName);

            var model = new BillingEmailViewModel(
                texts.Get($"{kind}_Title"),
                emoji,
                texts.Get("Greeting"),
                paragraphs(texts, facts),
                withPayButton && invoice.HostedUrl is not null ? texts.Get("Pay", facts.Amount) : null,
                withPayButton ? invoice.HostedUrl : null,
                notes(texts, facts),
                appUrl,
                texts.Get("OpenInApp"));

            await mediator.Send(
                new SendEmail(
                    recipient.Email.Trim().ToLowerInvariant(),
                    recipient.Name,
                    culture,
                    model,
                    // Fusonic uses the subject key as subject if there is no resource for it, and runs it through string.Format
                    SubjectKey: subject.Replace("{", "{{").Replace("}", "}}"),
                    BccRecipient: appSettings.BccRecipient),
                cancellationToken);
        }
    }

    /// <summary>The texts of <c>BillingEmails(.de).resx</c> in one language.</summary>
    public sealed class LocalTexts(CultureInfo culture, bool german)
    {
        public bool German { get; } = german;

        public string Get(string key, params object?[] args)
        {
            var text = Texts.GetString(key, German ? CultureInfo.GetCultureInfo("de") : CultureInfo.InvariantCulture) ?? key;
            return args.Length == 0 ? text : string.Format(culture, text, args);
        }
    }
}

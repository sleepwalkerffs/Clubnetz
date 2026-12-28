using System.Globalization;
using System.Resources;
using Bookennis.Api.Business.Push;
using Bookennis.Api.Config;
using Bookennis.Api.Data;
using Bookennis.Api.Infrastructure;
using Bookennis.Domain.Notifications;
using Bookennis.Domain.WhatsNew;
using Bookennis.Domain.User;
using Fusonic.Extensions.Email;
using Microsoft.EntityFrameworkCore;

namespace Bookennis.Api.Business.WhatsNew;

/// <summary>Tells people about a published release by email and push. Who is told is decided by <see cref="PublishProductRelease"/>.</summary>
public interface IProductReleaseNotifier
{
    /// <summary>The email goes out in background jobs of <see cref="SendProductReleaseEmailBatch.BatchSize"/> recipients.</summary>
    public Task SendEmails(int releaseId, IReadOnlyList<ProductReleaseEmailRecipient> recipients, CancellationToken cancellationToken);

    /// <summary>The email as it would go out, also for a draft: once per language to the one recipient.</summary>
    public Task SendTestEmails(int releaseId, ProductReleaseEmailRecipient recipient, CancellationToken cancellationToken);

    /// <summary>
    /// A push for the people who run a club (everything that is new) and one for the other members (only what is for members; none when
    /// the release has nothing for them).
    /// </summary>
    public Task SendPush(ProductRelease release, IReadOnlyCollection<int> staffUserIds, IReadOnlyCollection<int> otherUserIds, CancellationToken cancellationToken);
}

public class ProductReleaseNotifier(AppDbContext context, IMediator mediator, IPushNotificationService push) : IProductReleaseNotifier
{
    public async Task SendEmails(int releaseId, IReadOnlyList<ProductReleaseEmailRecipient> recipients, CancellationToken cancellationToken)
    {
        foreach (var batch in recipients.Chunk(SendProductReleaseEmailBatch.BatchSize))
            await mediator.Send(new SendProductReleaseEmailBatch(releaseId, batch, IsTest: false), cancellationToken);
    }

    public async Task SendTestEmails(int releaseId, ProductReleaseEmailRecipient recipient, CancellationToken cancellationToken)
        => await mediator.Send(
            new SendProductReleaseEmailBatch(
                releaseId,
                [recipient with { Language = Language.English }, recipient with { Language = Language.German }],
                IsTest: true),
            cancellationToken);

    public async Task SendPush(ProductRelease release, IReadOnlyCollection<int> staffUserIds, IReadOnlyCollection<int> otherUserIds, CancellationToken cancellationToken)
    {
        var all = release.IncludedEntries.ToList();
        var forMembers = all.Where(e => e.Audience == ProductReleaseAudience.Members).ToList();

        await Notify(staffUserIds, all);
        await Notify(otherUserIds.Except(staffUserIds).ToList(), forMembers);

        async Task Notify(IReadOnlyCollection<int> userIds, List<ProductReleaseEntry> entries)
        {
            if (userIds.Count == 0 || entries.Count == 0)
                return;

            var recipients = await PushRecipients.ForUsers(context, NotificationType.ProductUpdate, userIds, exceptUserId: null, cancellationToken);
            await push.Notify(
                recipients,
                culture => new PushNotification(
                    release.IsUnreleased ? PushTexts.Get(culture, "ProductUpdate_Title") : PushTexts.Get(culture, "ProductUpdate_TitleVersion", release.Version),
                    ProductReleaseTexts.Summary(entries, ProductReleaseTexts.IsGerman(culture)),
                    "/whats-new",
                    $"product-release-{release.Id}"),
                cancellationToken);
        }
    }
}

/// <summary>
/// Sends the email about a release to one batch of recipients. Use <see cref="IProductReleaseNotifier"/>. A platform email: the texts
/// around the entries are in <c>Resources/Localization/ProductUpdateEmails(.de).resx</c>.
/// </summary>
public record SendProductReleaseEmailBatch(int ReleaseId, ProductReleaseEmailRecipient[] Recipients, bool IsTest) : ICommand
{
    public const int BatchSize = 50;

    // Runs as a background job: rendering and queueing a few hundred emails must not block the request
    [OutOfBand]
    public class Handler(AppDbContext context, IMediator mediator, AppSettings appSettings) : IRequestHandler<SendProductReleaseEmailBatch>
    {
        public async Task<Unit> Handle(SendProductReleaseEmailBatch request, CancellationToken cancellationToken)
        {
            var release = await context.ProductReleases
                .AsNoTracking()
                .Include(r => r.Entries)
                .SingleOrDefaultAsync(r => r.Id == request.ReleaseId, cancellationToken);

            // Gone or taken back in the meantime: nobody should read about what they can't find in the app
            if (release is null || (!release.IsPublished && !request.IsTest))
                return default;

            var appUrl = appSettings.AppUri.AbsoluteUri.TrimEnd('/');
            foreach (var recipient in request.Recipients)
            {
                var (subject, model) = ProductReleaseEmail.Build(release, recipient, appUrl);
                await mediator.Send(
                    new SendEmail(
                        recipient.Email,
                        $"{recipient.FirstName} {recipient.LastName}".Trim(),
                        recipient.Language.ToCultureInfo(),
                        model,
                        // Fusonic uses the subject key as subject if there is no resource for it, and runs it through string.Format
                        SubjectKey: (request.IsTest ? $"[Test] {subject}" : subject).Replace("{", "{{").Replace("}", "}}")),
                    cancellationToken);
            }

            return default;
        }
    }
}

/// <summary>Everything the email about a release shows, already in the language of the recipient.</summary>
[EmailView("Emails/ProductUpdateEmail")]
public record ProductUpdateEmailViewModel(
    string Title,
    string Emoji,
    string Greeting,
    string Intro,
    IReadOnlyList<ProductUpdateEmailItem> Items,
    string ButtonText,
    string ButtonUrl,
    IReadOnlyList<string> Notes)
{
    // Hangfire stores the email as JSON and reads it back in the job: plain lists can be read back, the lists of a collection expression can't
    public IReadOnlyList<ProductUpdateEmailItem> Items { get; init; } = Items.ToList();
    public IReadOnlyList<string> Notes { get; init; } = Notes.ToList();
}

/// <summary>One entry in the email. <c>Label</c> is a small line below the title, e.g. "For your members"; <c>null</c> = none.</summary>
public record ProductUpdateEmailItem(string Title, string Text, string? Label);

public static class ProductReleaseEmail
{
    public static (string Subject, ProductUpdateEmailViewModel Model) Build(ProductRelease release, ProductReleaseEmailRecipient recipient, string appUrl)
    {
        var german = recipient.Language == Language.German;
        var culture = recipient.Language.ToCultureInfo();
        string Text(string key, params object?[] args) => ProductReleaseTexts.Get(culture, german, key, args);

        var items = release.IncludedEntries
            .Select(e => new ProductUpdateEmailItem(
                german ? e.TitleDe : e.TitleEn,
                german ? e.TextDe : e.TextEn,
                e.Audience == ProductReleaseAudience.Members ? Text("Label_Members") : null))
            .ToList();
        var hasNewsForMembers = release.IncludedEntries.Any(e => e.Audience == ProductReleaseAudience.Members);

        var model = new ProductUpdateEmailViewModel(
            release.IsUnreleased ? Text("Title") : Text("TitleVersion", release.Version),
            "✨",
            string.IsNullOrWhiteSpace(recipient.FirstName) ? Text("GreetingNoName") : Text("Greeting", recipient.FirstName.Trim()),
            Text("Intro"),
            items,
            Text("Button"),
            // Without a club in the address: the app opens the page in the club of the reader
            $"{appUrl}/whats-new",
            [
                .. hasNewsForMembers ? new[] { Text("Note_TellMembers") } : [],
                Text("Note_Why"),
                Text("Note_Off"),
            ]);

        return (release.IsUnreleased ? Text("Subject") : Text("SubjectVersion", release.Version), model);
    }
}

/// <summary>The texts of <c>ProductUpdateEmails(.de).resx</c> and what push and email share.</summary>
public static class ProductReleaseTexts
{
    private static readonly ResourceManager Texts = new("Bookennis.Api.Resources.Localization.ProductUpdateEmails", typeof(ProductReleaseTexts).Assembly);

    public static bool IsGerman(CultureInfo culture) => culture.TwoLetterISOLanguageName == "de";

    public static string Get(CultureInfo culture, bool german, string key, params object?[] args)
    {
        var text = Texts.GetString(key, german ? CultureInfo.GetCultureInfo("de") : CultureInfo.InvariantCulture) ?? key;
        return args.Length == 0 ? text : string.Format(culture, text, args);
    }

    /// <summary>The titles of the first entries (highlights first) as one line, for a push notification.</summary>
    public static string Summary(IEnumerable<ProductReleaseEntry> entries, bool german)
    {
        var titles = entries
            .OrderByDescending(e => e.IsHighlight)
            .Select(e => german ? e.TitleDe : e.TitleEn)
            .ToList();
        var shown = titles.Take(3).ToList();
        var summary = string.Join(" · ", shown);
        return titles.Count > shown.Count ? $"{summary} …" : summary;
    }
}

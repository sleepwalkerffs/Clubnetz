using Bookennis.Api.Config;
using Bookennis.Api.Data;
using Bookennis.Domain.Exceptions;
using Bookennis.Domain.WhatsNew;
using Bookennis.Shared.Controller.WhatsNew;
using Fusonic.Extensions.Common.Entities;
using Microsoft.EntityFrameworkCore;

namespace Bookennis.Api.Business.WhatsNew;

/// <summary>
/// The operator of the installation publishes a release: from now on the users see it under "What's new". With it, or later, the email
/// to the people who run a club and a push notification can go out, <b>each at most once per release</b>. Called again for a published
/// release it only sends what was not sent yet; when there is nothing left to do it answers
/// <see cref="ProductRelease.ErrorCode.ProductReleaseAlreadyPublished"/>.
/// </summary>
public record PublishProductRelease(int ReleaseId, int UserId, bool SendEmail, ReleasePushAudience Push) : ICommand
{
    public class Handler(AppDbContext context, IProductReleaseNotifier notifier, AppSettings appSettings) : IRequestHandler<PublishProductRelease>
    {
        public async Task<Unit> Handle(PublishProductRelease request, CancellationToken cancellationToken)
        {
            var release = await context.ProductReleases.Include(r => r.Entries).SingleOrDefaultAsync(r => r.Id == request.ReleaseId, cancellationToken)
                          ?? throw new EntityNotFoundException(typeof(ProductRelease), request.ReleaseId);

            var now = DateTimeOffset.UtcNow;
            var sendEmail = request.SendEmail && release.EmailSentAt is null;
            // Without push keys nothing would go out: the one push of the release is not used up
            var sendPush = request.Push != ReleasePushAudience.None && release.PushSentAt is null && appSettings.Push.IsConfigured;
            if (release.IsPublished && !sendEmail && !sendPush)
                throw new PreconditionException(ProductRelease.ErrorCode.ProductReleaseAlreadyPublished, $"Release {release.Version} is published already.");
            if (!release.IsPublished)
                release.Publish(request.UserId, now);
            else if (!release.Entries.Any(e => e.IsIncluded))
                throw new PreconditionException(ProductRelease.ErrorCode.ProductReleaseHasNoEntries, $"Release {release.Version} has no entry to show.");

            var emailRecipients = sendEmail ? await ProductReleaseRecipients.ForEmail(context, cancellationToken) : [];
            // Nobody to write to: the one email of the release is not used up
            sendEmail = emailRecipients.Count > 0;
            if (sendEmail)
                release.MarkEmailSent(emailRecipients.Count, now);

            List<int> staffUserIds = [];
            List<int> memberUserIds = [];
            if (sendPush)
            {
                staffUserIds = await ProductReleaseRecipients.StaffUserIds(context, cancellationToken);
                if (request.Push == ReleasePushAudience.Members)
                    memberUserIds = await ProductReleaseRecipients.MemberUserIds(context, cancellationToken);
                release.MarkPushSent(now);
            }

            // Saved first: a release is never announced twice, even when sending fails half way
            await context.SaveChangesAsync(cancellationToken);

            if (sendEmail)
                await notifier.SendEmails(release.Id, emailRecipients, cancellationToken);
            if (sendPush)
                await notifier.SendPush(release, staffUserIds, memberUserIds, cancellationToken);

            return default;
        }
    }
}

/// <summary>Takes a published release back to a draft. What was sent stays sent and is not sent again when it is published again.</summary>
public record UnpublishProductRelease(int ReleaseId) : ICommand
{
    public class Handler(AppDbContext context) : IRequestHandler<UnpublishProductRelease>
    {
        public async Task<Unit> Handle(UnpublishProductRelease request, CancellationToken cancellationToken)
        {
            var release = await context.ProductReleases.SingleOrDefaultAsync(r => r.Id == request.ReleaseId, cancellationToken)
                          ?? throw new EntityNotFoundException(typeof(ProductRelease), request.ReleaseId);
            release.Unpublish();
            await context.SaveChangesAsync(cancellationToken);
            return default;
        }
    }
}

/// <summary>The email about a release, draft or not, to the administrator who asks for it: once in English and once in German.</summary>
public record SendProductReleaseTestEmail(int ReleaseId, int UserId) : ICommand
{
    public enum ErrorCode
    {
        /// <summary>The account of the administrator has no email address.</summary>
        ProductReleaseTestEmailNoAddress = 0,
    }

    public class Handler(AppDbContext context, IProductReleaseNotifier notifier) : IRequestHandler<SendProductReleaseTestEmail>
    {
        public async Task<Unit> Handle(SendProductReleaseTestEmail request, CancellationToken cancellationToken)
        {
            if (!await context.ProductReleases.AnyAsync(r => r.Id == request.ReleaseId, cancellationToken))
                throw new EntityNotFoundException(typeof(ProductRelease), request.ReleaseId);

            var user = await context.Users.AsNoTracking().SingleOrDefaultAsync(u => u.Id == request.UserId, cancellationToken)
                       ?? throw new EntityNotFoundException(typeof(Domain.User.User), request.UserId);
            if (string.IsNullOrWhiteSpace(user.Email))
                throw new PreconditionException(ErrorCode.ProductReleaseTestEmailNoAddress, "The account has no email address.");

            await notifier.SendTestEmails(
                request.ReleaseId,
                new ProductReleaseEmailRecipient(user.Id, user.Email.Trim().ToLowerInvariant(), user.FirstName, user.LastName, user.Language),
                cancellationToken);
            return default;
        }
    }
}

/// <summary>The operator rewrites an entry, switches it off or makes it a highlight. From then on the files no longer overwrite its texts.</summary>
public record UpdateProductReleaseEntry(int ReleaseId, int EntryId, UpdateReleaseEntryModel Model) : ICommand
{
    public class Handler(AppDbContext context) : IRequestHandler<UpdateProductReleaseEntry>
    {
        public async Task<Unit> Handle(UpdateProductReleaseEntry request, CancellationToken cancellationToken)
        {
            var release = await context.ProductReleases.Include(r => r.Entries).SingleOrDefaultAsync(r => r.Id == request.ReleaseId, cancellationToken)
                          ?? throw new EntityNotFoundException(typeof(ProductRelease), request.ReleaseId);
            var entry = release.Entries.SingleOrDefault(e => e.Id == request.EntryId)
                        ?? throw new EntityNotFoundException(typeof(ProductReleaseEntry), request.EntryId);

            var model = request.Model;
            // The users must not end up with an empty release
            if (release.IsPublished && !model.IsIncluded && release.Entries.All(e => e == entry || !e.IsIncluded))
                throw new PreconditionException(ProductRelease.ErrorCode.ProductReleaseHasNoEntries, $"Release {release.Version} would have no entry to show.");

            entry.Edit(model.TitleEn ?? string.Empty, model.TextEn ?? string.Empty, model.TitleDe ?? string.Empty, model.TextDe ?? string.Empty, model.IsHighlight, model.IsIncluded);
            await context.SaveChangesAsync(cancellationToken);
            return default;
        }
    }
}

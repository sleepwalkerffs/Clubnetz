using Bookennis.Api.Config;
using Bookennis.Api.Data;
using Bookennis.Domain.WhatsNew;
using Bookennis.Shared.Controller.WhatsNew;
using Fusonic.Extensions.Common.Entities;
using Microsoft.EntityFrameworkCore;
using SharedModule = Bookennis.Shared.Controller.Billing.ClubModule;
using SharedPermission = Bookennis.Shared.Controller.Permissions.Permission;

namespace Bookennis.Api.Business.WhatsNew;

/// <summary>All releases for the operator of the installation: the drafts first (what is not released yet after the versions), then the published ones, newest first.</summary>
public record GetAdminProductReleases : IQuery<AdminReleaseList>
{
    public class Handler(AppDbContext context, AppSettings appSettings) : IRequestHandler<GetAdminProductReleases, AdminReleaseList>
    {
        public async Task<AdminReleaseList> Handle(GetAdminProductReleases request, CancellationToken cancellationToken)
        {
            var releases = await context.ProductReleases.AsNoTracking().Include(r => r.Entries).ToListAsync(cancellationToken);

            var publisherIds = releases.Where(r => r.PublishedByUserId != null).Select(r => r.PublishedByUserId!.Value).Distinct().ToList();
            var publishers = await context.Users
                .Where(u => publisherIds.Contains(u.Id))
                .Select(u => new { u.Id, Name = (u.FirstName + " " + u.LastName).Trim() })
                .ToDictionaryAsync(u => u.Id, u => u.Name, cancellationToken);

            return new AdminReleaseList
            {
                Releases = releases
                    .OrderBy(r => r.IsPublished)
                    .ThenByDescending(r => r.PublishedAt)
                    .ThenBy(r => r.IsUnreleased)
                    .ThenByDescending(r => r.ReleasedOn)
                    .ThenByDescending(r => r.Id)
                    .Select(r => new AdminReleaseDto
                    {
                        Id = r.Id,
                        Version = r.Version,
                        ReleasedOn = r.ReleasedOn,
                        PublishedAt = r.PublishedAt,
                        PublishedByName = r.PublishedByUserId is { } userId ? publishers.GetValueOrDefault(userId) : null,
                        EmailSentAt = r.EmailSentAt,
                        EmailRecipientCount = r.EmailRecipientCount,
                        PushSentAt = r.PushSentAt,
                        Entries = r.Entries
                            .OrderBy(e => e.SortOrder)
                            .ThenBy(e => e.Key, StringComparer.Ordinal)
                            .Select(e => ProductReleaseMapper.ToDto(e, new AdminReleaseEntryDto { Id = e.Id, SortOrder = e.SortOrder, IsIncluded = e.IsIncluded, IsEdited = e.IsEdited }))
                            .ToList(),
                    })
                    .ToList(),
                EmailRecipientCount = (await ProductReleaseRecipients.ForEmail(context, cancellationToken)).Count,
                IsPushConfigured = appSettings.Push.IsConfigured,
                PublishesAutomatically = appSettings.Demo.Enabled || appSettings.Platform.AutoPublishReleaseNotes,
            };
        }
    }
}

/// <summary>
/// "What's new" for a signed-in user: the last <see cref="MaxReleases"/> published releases with their included entries, the same for
/// everybody (the notes are public; the app shows each reader the entries for their role in the open club). A release is unread when it
/// was published after the user last opened the page; somebody who never did has not missed what was published before they registered.
/// </summary>
public record GetWhatsNewReleases(int UserId) : IQuery<WhatsNewResult>
{
    public const int MaxReleases = 12;

    public class Handler(AppDbContext context) : IRequestHandler<GetWhatsNewReleases, WhatsNewResult>
    {
        public async Task<WhatsNewResult> Handle(GetWhatsNewReleases request, CancellationToken cancellationToken)
        {
            var user = await context.Users
                           .Where(u => u.Id == request.UserId)
                           .Select(u => new { u.WhatsNewSeenAt, u.Metadata.Created })
                           .SingleOrDefaultAsync(cancellationToken)
                       ?? throw new EntityNotFoundException(typeof(Domain.User.User), request.UserId);
            var readUntil = user.WhatsNewSeenAt ?? new DateTimeOffset(DateTime.SpecifyKind(user.Created, DateTimeKind.Utc));

            var releases = await context.ProductReleases
                .AsNoTracking()
                .Include(r => r.Entries.Where(e => e.IsIncluded))
                .Where(r => r.PublishedAt != null && r.Entries.Any(e => e.IsIncluded))
                .OrderByDescending(r => r.PublishedAt)
                .Take(MaxReleases)
                .ToListAsync(cancellationToken);

            return new WhatsNewResult
            {
                Releases = releases
                    .Select(r => new WhatsNewReleaseDto
                    {
                        Id = r.Id,
                        Version = r.Version,
                        PublishedAt = r.PublishedAt!.Value,
                        IsUnread = r.PublishedAt > readUntil,
                        Entries = r.IncludedEntries.Select(e => ProductReleaseMapper.ToDto(e, new WhatsNewEntryDto())).ToList(),
                    })
                    .ToList(),
            };
        }
    }
}

/// <summary>
/// The user opened "What's new" (or closed its card): everything published until <see cref="Until"/> counts as read. The app sends the
/// newest release it showed, so that one published in the meantime stays new; without it everything until now is read.
/// </summary>
public record MarkWhatsNewSeen(int UserId, DateTimeOffset? Until = null) : ICommand
{
    public class Handler(AppDbContext context) : IRequestHandler<MarkWhatsNewSeen>
    {
        public async Task<Unit> Handle(MarkWhatsNewSeen request, CancellationToken cancellationToken)
        {
            var user = await context.Users.SingleOrDefaultAsync(u => u.Id == request.UserId, cancellationToken)
                       ?? throw new EntityNotFoundException(typeof(Domain.User.User), request.UserId);
            user.MarkWhatsNewSeen(DateTimeOffset.UtcNow, request.Until);
            await context.SaveChangesAsync(cancellationToken);
            return default;
        }
    }
}

public static class ProductReleaseMapper
{
    public static T ToDto<T>(ProductReleaseEntry entry, T dto)
        where T : WhatsNewEntryDto
        => dto with
        {
            Key = entry.Key,
            Audience = (ReleaseAudience)entry.Audience,
            // Stored as names: the files hold names, and the shared enums have the same ones
            Permissions = (entry.Permissions ?? string.Empty)
                .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Select(name => Enum.TryParse<SharedPermission>(name, out var permission) ? permission : (SharedPermission?)null)
                .OfType<SharedPermission>()
                .ToList(),
            Module = Enum.TryParse<SharedModule>(entry.Module, out var module) ? module : null,
            Link = entry.Link,
            IsHighlight = entry.IsHighlight,
            TitleEn = entry.TitleEn,
            TextEn = entry.TextEn,
            TitleDe = entry.TitleDe,
            TextDe = entry.TextDe,
        };
}

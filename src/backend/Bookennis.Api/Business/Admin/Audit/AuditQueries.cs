using System.Globalization;
using System.Linq.Expressions;
using Bookennis.Api.Data;
using Bookennis.Api.Infrastructure;
using Bookennis.Api.Infrastructure.Audit;
using Bookennis.Shared.Controller.Admin.Audit;
using Fusonic.Extensions.Common.Entities;
using Microsoft.EntityFrameworkCore;

namespace Bookennis.Api.Business.Admin.Audit;

/// <summary>
/// The entries of the audit log for the explorer, newest first, one page at a time. Keyset paging on (<c>OccurredAt</c>, <c>Id</c>) instead of
/// page numbers, so a page stays fast however big the table gets; there is no total count for the same reason.
/// </summary>
public record GetAuditEvents(AuditEventFilter Filter) : IQuery<AuditEventPage>
{
    /// <summary>How many older entries of the last request of a page are added to it, so the list can show the request whole.</summary>
    public const int MaxRequestTail = 100;

    public class Handler(AppDbContext context, IUserLanguageAccessor languageAccessor) : IRequestHandler<GetAuditEvents, AuditEventPage>
    {
        public async Task<AuditEventPage> Handle(GetAuditEvents request, CancellationToken cancellationToken)
        {
            var filter = request.Filter;
            var pageSize = Math.Clamp(filter.PageSize, 1, AuditEventFilter.MaxPageSize);

            var filtered = AuditQueryHelpers.Apply(context.AuditEvents.AsNoTracking(), filter);
            var query = filtered;

            if (AuditCursor.TryParse(filter.Cursor, out var at, out var id))
                query = query.Where(e => e.OccurredAt < at || (e.OccurredAt == at && e.Id < id));

            var events = await query.OrderByDescending(e => e.OccurredAt).ThenByDescending(e => e.Id)
                                    .Take(pageSize + 1)
                                    .Select(AuditQueryHelpers.ToListItem)
                                    .ToListAsync(cancellationToken);

            var hasMore = events.Count > pageSize;
            if (hasMore)
                events.RemoveAt(events.Count - 1);

            // The page may end in the middle of a request: the rest of that request comes along (and again with the next page)
            var tail = new List<AuditEventListItem>();
            if (hasMore && events[^1] is { } last && last.CorrelationId != Guid.Empty)
            {
                tail = await filtered.Where(e => e.CorrelationId == last.CorrelationId && (e.OccurredAt < last.OccurredAt || (e.OccurredAt == last.OccurredAt && e.Id < last.Id)))
                                     .OrderByDescending(e => e.OccurredAt).ThenByDescending(e => e.Id)
                                     .Take(MaxRequestTail)
                                     .Select(AuditQueryHelpers.ToListItem)
                                     .ToListAsync(cancellationToken);
            }

            var items = await AuditQueryHelpers.WithNames(context, [.. events, .. tail], new AuditViewer(languageAccessor.GetCultureInfo(), 0), cancellationToken);

            return new AuditEventPage
            {
                Items = items.Take(events.Count).ToList(),
                RequestTail = items.Skip(events.Count).ToList(),
                NextCursor = hasMore ? AuditCursor.Format(events[^1].OccurredAt, events[^1].Id) : null
            };
        }
    }
}

/// <summary>
/// One entry with the changed fields and everything else that happened in the same request or job, each with its changed fields:
/// the explorer shows a request as a whole. Ids and raw values come with what they mean (<see cref="AuditReadableValues"/>).
/// </summary>
/// <param name="Id">The entry.</param>
/// <param name="UtcOffsetMinutes">The offset of the viewer's clock, for the times of entries without a club.</param>
public record GetAuditEvent(long Id, int UtcOffsetMinutes = 0) : IQuery<AuditEventDetail>
{
    private const int MaxRelated = 200;

    public class Handler(AppDbContext context, IUserLanguageAccessor languageAccessor) : IRequestHandler<GetAuditEvent, AuditEventDetail>
    {
        private static readonly Func<AuditEvent, AuditEventListItem> ToListItem = AuditQueryHelpers.ToListItem.Compile();

        public async Task<AuditEventDetail> Handle(GetAuditEvent request, CancellationToken cancellationToken)
        {
            var e = await context.AuditEvents.AsNoTracking().SingleOrDefaultAsync(x => x.Id == request.Id, cancellationToken)
                    ?? throw new EntityNotFoundException(typeof(AuditEvent), request.Id);

            var related = await context.AuditEvents.AsNoTracking()
                                       .Where(x => x.CorrelationId == e.CorrelationId && x.Id != e.Id)
                                       .OrderBy(x => x.Id)
                                       .Take(MaxRelated)
                                       .ToListAsync(cancellationToken);

            List<AuditEvent> all = [e, .. related];
            var sources = all.Select(x => new AuditSource(x.Id, x.ClubId, x.EntityType, x.EntityId, x.Changes)).ToList();
            var readable = await AuditReadableValues.Load(context, sources, new AuditViewer(languageAccessor.GetCultureInfo(), request.UtcOffsetMinutes), cancellationToken);
            var items = await AuditQueryHelpers.WithClubNames(context, all.Select(ToListItem).ToList(), cancellationToken);
            items = items.Select(i => i with { EntityLabel = readable.EntityLabel(i.EntityType, i.EntityId) }).ToList();

            return new AuditEventDetail
            {
                Event = items[0],
                ActorEmail = e.ActorEmail,
                IpAddress = e.IpAddress,
                UserAgent = e.UserAgent,
                DurationMs = e.DurationMs,
                Changes = readable.Changes(sources[0]),
                TimeZoneId = readable.TimeZoneId(e.ClubId),
                Related = items.Skip(1).Select((item, index) => new AuditRelatedEvent { Event = item, Changes = readable.Changes(sources[index + 1]) }).ToList()
            };
        }
    }
}

/// <summary>What the filters of the explorer offer: the clubs, the entity types of the model and the actions of the app. Taken from the code, not the table.</summary>
public record GetAuditFilterOptions : IQuery<AuditFilterOptions>
{
    private static readonly string[] DataActions = [AuditChangeCollector.Created, AuditChangeCollector.Modified, AuditChangeCollector.Deleted, AccessDeniedAudit.Action];

    public class Handler(AppDbContext context) : IRequestHandler<GetAuditFilterOptions, AuditFilterOptions>
    {
        public async Task<AuditFilterOptions> Handle(GetAuditFilterOptions request, CancellationToken cancellationToken)
        {
            var entityTypes = context.Model.GetEntityTypes()
                                     .Where(t => !t.IsOwned() && t.ClrType != typeof(AuditEvent))
                                     .Select(t => t.ShortName())
                                     .Distinct()
                                     .Order(StringComparer.Ordinal)
                                     .ToList();

            var clubs = await context.Clubs.IgnoreQueryFilters()
                                     .OrderBy(c => c.Name)
                                     .Select(c => new AuditClubOption(c.Id, c.Name))
                                     .ToListAsync(cancellationToken);

            return new AuditFilterOptions
            {
                EntityTypes = entityTypes,
                Actions = [.. DataActions, .. AuditRequestKinds.LoggedActions.Except(DataActions)],
                Clubs = clubs
            };
        }
    }
}

public static class AuditQueryHelpers
{
    public static IQueryable<AuditEvent> Apply(IQueryable<AuditEvent> query, AuditEventFilter filter)
    {
        if (filter.From is { } from)
            query = query.Where(e => e.OccurredAt >= DateTime.SpecifyKind(from, DateTimeKind.Utc));
        if (filter.To is { } to)
            query = query.Where(e => e.OccurredAt < DateTime.SpecifyKind(to, DateTimeKind.Utc));
        if (filter.ClubId is { } clubId)
            query = query.Where(e => e.ClubId == clubId);
        if (filter.UserId is { } userId)
            query = query.Where(e => e.ActorUserId == userId || e.SubjectUserId == userId || e.ImpersonatorUserId == userId);
        if (filter.Kinds is { Count: > 0 } kinds)
            query = query.Where(e => kinds.Contains(e.Kind));
        if (filter.Outcomes is { Count: > 0 } outcomes)
            query = query.Where(e => outcomes.Contains(e.Outcome));
        if (!string.IsNullOrWhiteSpace(filter.EntityType))
            query = query.Where(e => e.EntityType == filter.EntityType);
        if (!string.IsNullOrWhiteSpace(filter.EntityId))
            query = query.Where(e => e.EntityId == filter.EntityId.Trim());
        if (!string.IsNullOrWhiteSpace(filter.Action))
            query = query.Where(e => e.Action == filter.Action);
        if (filter.ImpersonatedOnly)
            query = query.Where(e => e.ImpersonatorUserId != null);
        if (filter.ApiKeyOnly)
            query = query.Where(e => e.ApiKeyId != null);
        if (filter.CorrelationId is { } correlationId)
            query = query.Where(e => e.CorrelationId == correlationId);
        if (QueryUtil.Escape(filter.Search) is { } search)
            query = query.Where(e => EF.Functions.ILike(e.SearchText, search, QueryUtil.EscapeCharacter));

        return query;
    }

    public static readonly Expression<Func<AuditEvent, AuditEventListItem>> ToListItem = e => new AuditEventListItem
    {
        Id = e.Id,
        OccurredAt = e.OccurredAt,
        CorrelationId = e.CorrelationId,
        Kind = e.Kind,
        Action = e.Action,
        Outcome = e.Outcome,
        ErrorCode = e.ErrorCode,
        ClubId = e.ClubId,
        EntityType = e.EntityType,
        EntityId = e.EntityId,
        SubjectUserId = e.SubjectUserId,
        SubjectName = e.SubjectName,
        ActorUserId = e.ActorUserId,
        ActorName = e.ActorName,
        ImpersonatorUserId = e.ImpersonatorUserId,
        ImpersonatorName = e.ImpersonatorName,
        ApiKeyId = e.ApiKeyId,
        System = e.System,
        Request = e.Request,
        Summary = e.Summary
    };

    /// <summary>The names of the clubs and what the records of the entries are called today.</summary>
    public static async Task<List<AuditEventListItem>> WithNames(AppDbContext context, List<AuditEventListItem> items, AuditViewer viewer, CancellationToken cancellationToken)
    {
        items = await WithClubNames(context, items, cancellationToken);
        var sources = items.Where(i => i.EntityId is not null).Select(i => new AuditSource(i.Id, i.ClubId, i.EntityType, i.EntityId, null)).ToList();
        if (sources.Count == 0)
            return items;

        var readable = await AuditReadableValues.Load(context, sources, viewer, cancellationToken);
        return items.Select(i => i with { EntityLabel = readable.EntityLabel(i.EntityType, i.EntityId) }).ToList();
    }

    /// <summary>The names of the clubs on the page. A deleted club has none, the explorer shows its id.</summary>
    public static async Task<List<AuditEventListItem>> WithClubNames(AppDbContext context, List<AuditEventListItem> items, CancellationToken cancellationToken)
    {
        var ids = items.Where(i => i.ClubId != null).Select(i => i.ClubId!.Value).Distinct().ToList();
        if (ids.Count == 0)
            return items;

        var names = await context.Clubs.IgnoreQueryFilters().Where(c => ids.Contains(c.Id)).ToDictionaryAsync(c => c.Id, c => c.Name, cancellationToken);
        return items.Select(i => i.ClubId is { } id && names.TryGetValue(id, out var name) ? i with { ClubName = name } : i).ToList();
    }
}

/// <summary>The position after the last entry of a page: <c>{ticks}_{id}</c>.</summary>
public static class AuditCursor
{
    public static string Format(DateTime occurredAt, long id) => string.Create(CultureInfo.InvariantCulture, $"{occurredAt.Ticks}_{id}");

    public static bool TryParse(string? cursor, out DateTime occurredAt, out long id)
    {
        occurredAt = default;
        id = 0;
        var parts = cursor?.Split('_');
        if (parts is not { Length: 2 }
            || !long.TryParse(parts[0], CultureInfo.InvariantCulture, out var ticks)
            || !long.TryParse(parts[1], CultureInfo.InvariantCulture, out id)
            || ticks < DateTime.MinValue.Ticks || ticks > DateTime.MaxValue.Ticks)
            return false;

        occurredAt = new DateTime(ticks, DateTimeKind.Utc);
        return true;
    }
}

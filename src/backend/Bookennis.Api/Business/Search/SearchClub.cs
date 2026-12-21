using System.Linq.Expressions;
using Bookennis.Api.Business.Billing;
using Bookennis.Api.Business.Clubs;
using Bookennis.Api.Business.Members;
using Bookennis.Api.Business.Permissions;
using Bookennis.Api.Business.Teams;
using Bookennis.Api.Data;
using Bookennis.Domain.Accounting;
using Bookennis.Domain.Billing;
using Bookennis.Domain.Members;
using Bookennis.Domain.Permissions;
using Bookennis.Shared.Controller.Search;
using Microsoft.EntityFrameworkCore;

namespace Bookennis.Api.Business.Search;

/// <summary>
/// Searches the content of the club for the menu. Every word of <paramref name="Text"/> has to be found; at most <see cref="HitsPerKind"/> hits per kind.
/// <para>
/// The search never shows more than the pages do: each kind is only looked into when the user may open its page (permission and module), and members
/// who are not active don't find other members. <paramref name="IsAdministrator"/>: an application administrator who is not a member (support mode) finds everything.
/// </para>
/// </summary>
public record SearchClub(int ClubId, int UserId, string? Text, bool IsAdministrator) : IQuery<ClubSearchResult>
{
    public const int HitsPerKind = 5;
    public const int MinLength = 2;
    public const int MaxLength = 100;
    private const int MaxWords = 6;

    public class Handler(AppDbContext context) : IRequestHandler<SearchClub, ClubSearchResult>
    {
        public async Task<ClubSearchResult> Handle(SearchClub request, CancellationToken cancellationToken)
        {
            var text = request.Text?.Trim() ?? "";
            if (text.Length < MinLength)
                return new ClubSearchResult();

            var patterns = text[..Math.Min(text.Length, MaxLength)]
                .Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Distinct()
                .Take(MaxWords)
                .Select(word => QueryUtil.Escape(word)!)
                .ToList();

            var access = await GetAccess(request, cancellationToken);
            if (access is null)
                return new ClubSearchResult();

            var region = await context.GetClubRegion(request.ClubId, cancellationToken);
            var search = new Search(request.ClubId, request.UserId, patterns, region, region.Today());

            var hits = new List<SearchHitDto>();
            // Other members open the profile of a player, which is part of the module Statistics
            if (access.IsActive && (access.Has(Permission.MembersView) || access.Has(ClubModule.Statistics)))
                hits.AddRange(await Members(search, access.Has(Permission.MembersView), cancellationToken));
            if (access.IsClubMember)
            {
                hits.AddRange(await News(search, access.Has(Permission.AnnouncementsManage), cancellationToken));
                hits.AddRange(await Events(search, cancellationToken));
            }

            hits.AddRange(await Teams(search, access.IsActive, cancellationToken));
            if (access.IsClubMember)
                hits.AddRange(await TeamMatches(search, cancellationToken));
            if (access.Has(Permission.CourtBlockingsManage))
                hits.AddRange(await CourtBlockings(search, cancellationToken));
            if (access.Has(Permission.PaymentsManage) && access.Has(ClubModule.MemberManagement))
                hits.AddRange(await MembershipPlans(search, cancellationToken));
            if (access.Has(Permission.AccountingRead) && access.Has(ClubModule.Accounting))
            {
                hits.AddRange(await Invoices(search, cancellationToken));
                hits.AddRange(await AccountingEntries(search, cancellationToken));
            }

            return new ClubSearchResult { Hits = hits };
        }

        private sealed record Search(int ClubId, int UserId, List<string> Patterns, ClubRegion Region, DateOnly Today);

        /// <summary>
        /// What the user may open. <c>IsClubMember</c>: has the role User (or is an admin), so sees news, events and the match overview (policies
        /// ClubMember and TeamMatchViewer).
        /// </summary>
        private sealed record Access(bool IsActive, bool IsClubMember, IReadOnlyCollection<Permission> Permissions, IReadOnlyCollection<ClubModule> Modules)
        {
            public bool Has(Permission permission) => Permissions.Contains(permission);
            public bool Has(ClubModule module) => Modules.Contains(module);
        }

        private async Task<Access?> GetAccess(SearchClub request, CancellationToken cancellationToken)
        {
            var modules = await context.GetActiveClubModules(request.ClubId, cancellationToken);
            var member = await context.ClubMembers
                .Where(m => m.ClubId == request.ClubId && m.UserId == request.UserId)
                .Select(m => new { m.Id, m.UserRoles })
                .FirstOrDefaultAsync(cancellationToken);

            if (member is null)
                return request.IsAdministrator ? new Access(true, true, PermissionCatalog.All.Select(p => p.Permission).ToList(), modules) : null;

            return new Access(
                await ActiveMembership.IsActive(context, request.ClubId, member.Id, cancellationToken),
                member.UserRoles.Contains(MemberRole.User) || member.UserRoles.Contains(MemberRole.Admin),
                await PermissionEvaluator.GetEffective(context, request.ClubId, member.Id, member.UserRoles, cancellationToken),
                modules);
        }

        /// <summary>The players of the active season, like in the booking dialog. Who may open the member list finds every member.</summary>
        private async Task<List<SearchHitDto>> Members(Search search, bool all, CancellationToken cancellationToken)
        {
            var members = context.ClubMembers.Where(m => m.ClubId == search.ClubId);
            if (!all)
            {
                members = members.Where(m => context.MemberSeasons.Any(ms => ms.MemberId == m.Id
                    && context.Seasons.Any(s => s.Id == ms.SeasonId && s.ClubId == search.ClubId && s.Period.From <= search.Today && search.Today <= s.Period.To)));
            }

            var rows = await members
                .Join(context.Users, m => m.UserId, u => u.Id, (m, u) => new { m.Id, u.FullName, u.LastName })
                .MatchAll(search.Patterns, pattern => x => EF.Functions.ILike(x.FullName, pattern, QueryUtil.EscapeCharacter))
                .OrderBy(x => x.LastName).ThenBy(x => x.FullName).ThenBy(x => x.Id)
                .Take(HitsPerKind)
                .Select(x => new { x.Id, x.FullName })
                .ToListAsync(cancellationToken);

            return rows.ConvertAll(x => new SearchHitDto { Kind = SearchHitKind.Member, Id = x.Id, Title = x.FullName });
        }

        private async Task<List<SearchHitDto>> News(Search search, bool withExpired, CancellationToken cancellationToken)
        {
            var rows = await context.ClubAnnouncements
                .Where(a => a.ClubId == search.ClubId && (withExpired || a.ExpiresOn == null || a.ExpiresOn >= search.Today))
                .MatchAll(search.Patterns, pattern => a => EF.Functions.ILike(a.Title, pattern, QueryUtil.EscapeCharacter) || EF.Functions.ILike(a.Body, pattern, QueryUtil.EscapeCharacter))
                .OrderByDescending(a => a.PublishedAt).ThenByDescending(a => a.Id)
                .Take(HitsPerKind)
                .Select(a => new { a.Id, a.Title, a.PublishedAt })
                .ToListAsync(cancellationToken);

            return rows.ConvertAll(a => new SearchHitDto { Kind = SearchHitKind.News, Id = a.Id, Title = a.Title, Date = LocalDate(search, a.PublishedAt) });
        }

        /// <summary>Coming events first, the next one on top, then past ones.</summary>
        private async Task<List<SearchHitDto>> Events(Search search, CancellationToken cancellationToken)
            => await context.ClubEvents
                .Where(e => e.ClubId == search.ClubId)
                .MatchAll(search.Patterns, pattern => e => EF.Functions.ILike(e.Title, pattern, QueryUtil.EscapeCharacter)
                    || EF.Functions.ILike(e.Location!, pattern, QueryUtil.EscapeCharacter)
                    || EF.Functions.ILike(e.Description!, pattern, QueryUtil.EscapeCharacter))
                .OrderBy(e => (e.EndDate ?? e.StartDate) < search.Today)
                .ThenBy(e => (e.EndDate ?? e.StartDate) < search.Today ? null : (DateOnly?)e.StartDate)
                .ThenByDescending(e => e.StartDate).ThenBy(e => e.Id)
                .Take(HitsPerKind)
                .Select(e => new SearchHitDto { Kind = SearchHitKind.Event, Id = e.Id, Title = e.Title, Detail = e.Location, Date = e.StartDate })
                .ToListAsync(cancellationToken);

        /// <summary>The teams of the active season the user manages, or plays in (themself or a child of their family), which only active members see.</summary>
        private async Task<List<SearchHitDto>> Teams(Search search, bool withOwn, CancellationToken cancellationToken)
        {
            var season = await context.GetActiveSeason(search.ClubId, cancellationToken);
            if (season is null)
                return [];

            var scope = await TeamRights.ManageScope(context, search.ClubId, search.UserId, cancellationToken);
            var own = withOwn ? await ActiveMembership.OwnAndChildMemberIds(context, search.ClubId, search.UserId, cancellationToken) : [];
            var managesAll = scope == TeamManageScope.All;
            var managesYouth = scope != TeamManageScope.None;

            return await context.Teams
                .Where(t => t.ClubId == search.ClubId && t.SeasonId == season.Id
                            && (managesAll || (managesYouth && t.IsYouth) || t.Members.Any(m => own.Contains(m.MemberId))))
                .MatchAll(search.Patterns, pattern => t => EF.Functions.ILike(t.Name, pattern, QueryUtil.EscapeCharacter))
                .OrderBy(t => t.SortOrder).ThenBy(t => t.Name).ThenBy(t => t.Id)
                .Take(HitsPerKind)
                .Select(t => new SearchHitDto
                {
                    Kind = managesAll || (managesYouth && t.IsYouth) ? SearchHitKind.Team : SearchHitKind.MyTeam,
                    Id = t.Id,
                    Title = t.Name,
                })
                .ToListAsync(cancellationToken);
        }

        /// <summary>Matches of every team, coming ones first. Without the lineup, so they are the same for members who are not active.</summary>
        private async Task<List<SearchHitDto>> TeamMatches(Search search, CancellationToken cancellationToken)
        {
            var startOfToday = search.Region.StartOfDay(search.Today).ToUniversalTime();
            var rows = await context.TeamMatches
                .Where(m => m.ClubId == search.ClubId)
                .Join(context.Teams.Where(t => t.ClubId == search.ClubId), m => m.TeamId, t => t.Id,
                    (m, t) => new { m.Id, m.StartsAt, m.Opponent, m.Location, m.Round, TeamName = t.Name })
                .MatchAll(search.Patterns, pattern => x => EF.Functions.ILike(x.TeamName, pattern, QueryUtil.EscapeCharacter)
                    || EF.Functions.ILike(x.Opponent, pattern, QueryUtil.EscapeCharacter)
                    || EF.Functions.ILike(x.Location!, pattern, QueryUtil.EscapeCharacter)
                    || EF.Functions.ILike(x.Round!, pattern, QueryUtil.EscapeCharacter))
                .OrderBy(x => x.StartsAt < startOfToday)
                .ThenBy(x => x.StartsAt < startOfToday ? null : (DateTimeOffset?)x.StartsAt)
                .ThenByDescending(x => x.StartsAt).ThenBy(x => x.Id)
                .Take(HitsPerKind)
                .ToListAsync(cancellationToken);

            return rows.ConvertAll(x => new SearchHitDto
            {
                Kind = SearchHitKind.TeamMatch,
                Id = x.Id,
                Title = $"{x.TeamName} – {x.Opponent}",
                Detail = x.Location,
                Date = LocalDate(search, x.StartsAt),
            });
        }

        private async Task<List<SearchHitDto>> CourtBlockings(Search search, CancellationToken cancellationToken)
            => await context.CourtBlockings
                .Where(b => b.ClubId == search.ClubId && (b.RecurrenceEndDate ?? b.EndDate) >= search.Today)
                .MatchAll(search.Patterns, pattern => b => EF.Functions.ILike(b.Title, pattern, QueryUtil.EscapeCharacter))
                .OrderBy(b => b.StartDate).ThenBy(b => b.Id)
                .Take(HitsPerKind)
                .Select(b => new SearchHitDto { Kind = SearchHitKind.CourtBlocking, Id = b.Id, Title = b.Title, Date = b.StartDate })
                .ToListAsync(cancellationToken);

        /// <summary>The plans of every season, the newest season first.</summary>
        private async Task<List<SearchHitDto>> MembershipPlans(Search search, CancellationToken cancellationToken)
            => await context.MembershipPlans
                .Where(p => p.ClubId == search.ClubId)
                .MatchAll(search.Patterns, pattern => p => EF.Functions.ILike(p.Name, pattern, QueryUtil.EscapeCharacter))
                .Join(context.Seasons.Where(s => s.ClubId == search.ClubId), p => p.SeasonId, s => s.Id, (p, s) => new { p.Id, p.Name, p.PriceCents, p.SortOrder, s.Period.From })
                .OrderByDescending(x => x.From).ThenBy(x => x.SortOrder).ThenBy(x => x.Id)
                .Take(HitsPerKind)
                .Select(x => new SearchHitDto { Kind = SearchHitKind.MembershipPlan, Id = x.Id, Title = x.Name, Date = x.From, AmountCents = x.PriceCents })
                .ToListAsync(cancellationToken);

        private async Task<List<SearchHitDto>> Invoices(Search search, CancellationToken cancellationToken)
        {
            var rows = await context.Invoices
                .Where(i => i.ClubId == search.ClubId)
                .MatchAll(search.Patterns, pattern => i => EF.Functions.ILike(i.Number!, pattern, QueryUtil.EscapeCharacter)
                    || EF.Functions.ILike(i.RecipientName, pattern, QueryUtil.EscapeCharacter)
                    || EF.Functions.ILike(i.Subject!, pattern, QueryUtil.EscapeCharacter))
                .OrderByDescending(i => i.InvoiceDate).ThenByDescending(i => i.Id)
                .Take(HitsPerKind)
                .Select(i => new { i.Id, i.Number, i.RecipientName, i.Subject, i.InvoiceDate, i.TotalCents })
                .ToListAsync(cancellationToken);

            // A draft has no number yet
            return rows.ConvertAll(i => new SearchHitDto
            {
                Kind = SearchHitKind.Invoice,
                Id = i.Id,
                Title = i.Number is null ? i.RecipientName : $"{i.Number} · {i.RecipientName}",
                Detail = i.Subject,
                Date = i.InvoiceDate,
                AmountCents = i.TotalCents,
            });
        }

        private async Task<List<SearchHitDto>> AccountingEntries(Search search, CancellationToken cancellationToken)
            => await context.AccountingEntries
                .Where(e => e.ClubId == search.ClubId && e.Status == AccountingEntryStatus.Active)
                .MatchAll(search.Patterns, pattern => e => EF.Functions.ILike(e.Text, pattern, QueryUtil.EscapeCharacter)
                    || EF.Functions.ILike(e.CounterpartyName!, pattern, QueryUtil.EscapeCharacter))
                .OrderByDescending(e => e.Date).ThenByDescending(e => e.Id)
                .Take(HitsPerKind)
                .Select(e => new SearchHitDto
                {
                    Kind = SearchHitKind.AccountingEntry,
                    Id = e.Id,
                    Title = e.Text,
                    Detail = e.CounterpartyName,
                    Date = e.Date,
                    AmountCents = e.TransferAmountCents ?? e.Lines.Sum(l => l.AmountCents),
                })
                .ToListAsync(cancellationToken);

        private static DateOnly LocalDate(Search search, DateTimeOffset at) => search.Region.LocalDate(at);
    }
}

internal static class SearchQueryExtensions
{
    /// <summary>Every pattern has to match (in any of the columns <paramref name="match"/> looks at).</summary>
    public static IQueryable<T> MatchAll<T>(this IQueryable<T> query, IEnumerable<string> patterns, Func<string, Expression<Func<T, bool>>> match)
        => patterns.Aggregate(query, (current, pattern) => current.Where(match(pattern)));
}

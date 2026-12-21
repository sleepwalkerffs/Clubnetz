using Bookennis.Api.Business.Bookings;
using Bookennis.Api.Business.Clubs;
using Bookennis.Api.Business.CourtSales;
using Bookennis.Api.Business.Notifications;
using Bookennis.Api.Business.Push;
using Bookennis.Api.Business.Shared;
using Bookennis.Api.Data;
using Bookennis.Api.Infrastructure.Exceptions;
using Bookennis.Domain.Bookings;
using Bookennis.Domain.Exceptions;
using Bookennis.Domain.Teams;
using Bookennis.Global.Intervals;
using Bookennis.Shared.Controller.Teams;
using Fusonic.Extensions.Common.Entities;
using Microsoft.EntityFrameworkCore;

namespace Bookennis.Api.Business.Teams;

public enum TeamMatchErrorCode
{
    /// <summary>The match would delete bookings the sports director did not confirm (details: their number).</summary>
    TeamMatchHasConflictingBookings = 0,

    /// <summary>A court of a home match can't be booked (details: the court). The dry run tells why per court.</summary>
    TeamMatchCourtUnavailable = 1,

    /// <summary>The match has started: its time and courts can't be changed anymore, and it can't be cancelled.</summary>
    TeamMatchStarted = 2,

    /// <summary>Another team has a match on the court at that time (details: that team). A match never replaces another one.</summary>
    TeamMatchCourtHasMatch = 3,

    /// <summary>The court is for another sport than the team plays.</summary>
    TeamMatchCourtOtherSport = 4,
}

public static class TeamMatchRules
{
    /// <summary>Loads a match of the team, or throws <see cref="EntityNotFoundException"/>.</summary>
    public static async Task<TeamMatch> Load(AppDbContext context, int clubId, int teamId, int matchId, CancellationToken cancellationToken)
        => await context.TeamMatches.FirstOrDefaultAsync(m => m.Id == matchId && m.TeamId == teamId && m.ClubId == clubId, cancellationToken)
           ?? throw new EntityNotFoundException(typeof(TeamMatch), matchId);

    /// <summary>The match as the pages read it. <paramref name="courts"/> are the club's courts, <paramref name="bookings"/> the bookings of the match.</summary>
    public static TeamMatchDto ToDto(TeamMatch match, string teamName, bool isYouth, bool canManage, IReadOnlyDictionary<int, (string Name, string Alias, int SortOrder)> courts, IReadOnlyCollection<(int Id, int CourtId)> bookings) => new()
    {
        Id = match.Id,
        TeamId = match.TeamId,
        TeamName = teamName,
        IsYouth = isYouth,
        Opponent = match.Opponent,
        IsHome = match.IsHome,
        StartsAt = match.StartsAt,
        EndsAt = match.EndsAt,
        Courts = match.CourtIds
            .OrderBy(id => courts.TryGetValue(id, out var court) ? court.SortOrder : int.MaxValue)
            .ThenBy(id => id)
            .Select(id => new TeamMatchCourtDto(id, courts.TryGetValue(id, out var court) ? court.Name : "", bookings.Where(b => b.CourtId == id).Select(b => (int?)b.Id).FirstOrDefault(),
                match.TimeOf(id).From, match.TimeOf(id).To, courts.TryGetValue(id, out var named) && named.Alias.Length > 0 ? named.Alias : named.Name ?? ""))
            .ToList(),
        PlayModeId = match.PlayModeId,
        LineupSize = match.LineupSize,
        Round = match.Round,
        Location = match.Location,
        Comment = match.Comment,
        CanManage = canManage,
    };

    public static async Task<Dictionary<int, (string Name, string Alias, int SortOrder)>> Courts(AppDbContext context, int clubId, CancellationToken cancellationToken)
        => (await context.Courts.Where(c => c.ClubId == clubId).Select(c => new { c.Id, c.Name, c.Alias, c.SortOrder }).ToListAsync(cancellationToken))
            .ToDictionary(c => c.Id, c => (c.Name, c.Alias, c.SortOrder));

    /// <summary>
    /// The matches of the teams as the pages read them, ordered by start: with the courts, the caller's answers, and for the captain and the
    /// managers the counts of the answers. The lineup is shown when it was published or the caller leads the team; <paramref name="withNames"/>
    /// <c>false</c> (members who are not active) leaves it out.
    /// </summary>
    public static async Task<List<TeamMatchDto>> Read(AppDbContext context, int clubId, int userId, IQueryable<TeamMatch> matches, CancellationToken cancellationToken, bool withNames = true)
    {
        var list = await matches
            .Include(m => m.Availabilities)
            .Include(m => m.Lineup)
            .AsSplitQuery()
            .OrderBy(m => m.StartsAt)
            .ToListAsync(cancellationToken);

        if (list.Count == 0)
            return [];

        var teamIds = list.Select(m => m.TeamId).Distinct().ToList();
        var teams = await context.Teams
            .Where(t => teamIds.Contains(t.Id))
            .Select(t => new { t.Id, t.Name, t.IsYouth, t.SortOrder, t.CaptainMemberId, MemberIds = t.Members.Select(m => m.MemberId).ToList() })
            .ToDictionaryAsync(t => t.Id, cancellationToken);

        var ids = list.ConvertAll(m => m.Id);
        var bookings = (await context.Bookings
                .Where(b => b.TeamMatchId != null && ids.Contains(b.TeamMatchId.Value))
                .Select(b => new { MatchId = b.TeamMatchId!.Value, b.Id, b.CourtId, PlayerIds = b.Players.Select(p => p.MemberId).ToList() })
                .ToListAsync(cancellationToken))
            .ToLookup(b => b.MatchId);

        var courts = await Courts(context, clubId, cancellationToken);
        var scope = await TeamRights.ManageScope(context, clubId, userId, cancellationToken);
        var own = await Members.ActiveMembership.OwnAndChildMemberIds(context, clubId, userId, cancellationToken);
        var self = await context.ClubMembers.Where(m => m.UserId == userId && m.ClubId == clubId).Select(m => m.Id).ToListAsync(cancellationToken);

        var lineupIds = list.SelectMany(m => m.Lineup).Select(l => l.MemberId).Distinct().ToList();
        var names = withNames && lineupIds.Count > 0
            ? await (
                from member in context.ClubMembers
                join user in context.Users on member.UserId equals user.Id
                where lineupIds.Contains(member.Id)
                select new { member.Id, user.FullName }
            ).ToDictionaryAsync(m => m.Id, m => m.FullName, cancellationToken)
            : [];

        return list
            .OrderBy(m => m.StartsAt).ThenBy(m => teams[m.TeamId].SortOrder)
            .Select(match =>
            {
                var team = teams[match.TeamId];
                var canManage = scope.Covers(team.IsYouth);
                var canLead = canManage || (team.CaptainMemberId is { } captain && self.Contains(captain));
                var ofMatch = bookings[match.Id].ToList();
                var dto = ToDto(match, team.Name, team.IsYouth, canManage, courts, ofMatch.ConvertAll(b => (b.Id, b.CourtId)));
                var answers = match.Availabilities.Where(a => team.MemberIds.Contains(a.MemberId)).ToList();
                var showLineup = withNames && (match.LineupPublishedAt is not null || canLead);
                string? CourtOf(int memberId)
                    => ofMatch.FirstOrDefault(b => b.PlayerIds.Contains(memberId)) is { } booking && courts.TryGetValue(booking.CourtId, out var court) ? court.Name : null;

                return dto with
                {
                    CanLead = canLead,
                    OwnMemberIds = team.MemberIds.Where(own.Contains).ToList(),
                    MyAnswers = match.Availabilities.Where(a => own.Contains(a.MemberId)).Select(a => new TeamMatchAnswerDto(a.MemberId, (Bookennis.Shared.Controller.Teams.TeamMatchAnswer)a.Answer)).ToList(),
                    AnswerCounts = canLead
                        ? new TeamMatchAnswerCountsDto(
                            answers.Count(a => a.Answer == Bookennis.Domain.Teams.TeamMatchAnswer.Yes),
                            answers.Count(a => a.Answer == Bookennis.Domain.Teams.TeamMatchAnswer.Maybe),
                            answers.Count(a => a.Answer == Bookennis.Domain.Teams.TeamMatchAnswer.No),
                            team.MemberIds.Count - answers.Count)
                        : null,
                    Lineup = showLineup
                        ? match.Lineup
                            .OrderBy(l => l.IsSubstitute).ThenBy(l => l.Position)
                            .Select(l => new TeamMatchLineupPlayerDto(l.MemberId, names.GetValueOrDefault(l.MemberId, ""), l.IsSubstitute, l.IsSubstitute ? null : CourtOf(l.MemberId)))
                            .ToList()
                        : [],
                    LineupPublishedAt = match.LineupPublishedAt,
                };
            })
            .ToList();
    }
}

/// <summary>
/// What the match dialog needs for a local date (the planner passes the selected day): the teams of the season of that day the caller plans
/// matches for, the play modes and the courts.
/// </summary>
public record GetTeamMatchSetup(int ClubId, int UserId, DateOnly Date) : IQuery<TeamMatchSetupDto>
{
    public class Handler(AppDbContext context) : IRequestHandler<GetTeamMatchSetup, TeamMatchSetupDto>
    {
        public async Task<TeamMatchSetupDto> Handle(GetTeamMatchSetup request, CancellationToken cancellationToken)
        {
            var scope = await TeamGuard.EnsureManager(context, request.ClubId, request.UserId, cancellationToken);
            var season = await context.Seasons
                .Where(s => s.ClubId == request.ClubId && s.Period.From <= request.Date && request.Date <= s.Period.To)
                .Select(s => new { s.Id })
                .FirstOrDefaultAsync(cancellationToken);

            var teams = season is null
                ? []
                : await context.Teams
                    .Where(t => t.ClubId == request.ClubId && t.SeasonId == season.Id && (scope == TeamManageScope.All || t.IsYouth))
                    .OrderBy(t => t.SortOrder).ThenBy(t => t.Id)
                    .Select(t => new TeamMatchTeamDto(
                        t.Id,
                        t.Name,
                        t.IsYouth,
                        (Bookennis.Shared.Controller.Shared.Sport)t.Sport,
                        context.TeamMatches.Where(m => m.TeamId == t.Id && m.PlayModeId != null).OrderByDescending(m => m.StartsAt).Select(m => m.PlayModeId).FirstOrDefault(),
                        context.TeamMatches.Where(m => m.TeamId == t.Id).OrderByDescending(m => m.StartsAt).Select(m => (int?)m.LineupSize).FirstOrDefault()))
                    .ToListAsync(cancellationToken);

            var playModes = await context.PlayModes
                .Where(p => p.ClubId == request.ClubId)
                .OrderBy(p => p.Name)
                .Select(p => new { p.Id, p.Name, p.Color, p.CountsInStatistics })
                .ToListAsync(cancellationToken);
            var courts = await context.Courts
                .Where(c => c.ClubId == request.ClubId)
                .OrderBy(c => c.SortOrder).ThenBy(c => c.Name)
                .Select(c => new TeamCourtDto(c.Id, c.Name, (Bookennis.Shared.Controller.Shared.Sport)c.Sport))
                .ToListAsync(cancellationToken);

            return new TeamMatchSetupDto
            {
                SeasonId = season?.Id,
                Teams = teams,
                PlayModes = playModes.ConvertAll(p => new TeamPlayModeDto(p.Id, p.Name, p.Color.ToArgb(), p.CountsInStatistics)),
                Courts = courts,
            };
        }
    }
}

/// <summary>The matches of a team (past and upcoming), for its managers.</summary>
public record GetTeamMatches(int ClubId, int UserId, int TeamId) : IQuery<List<TeamMatchDto>>
{
    public class Handler(AppDbContext context) : IRequestHandler<GetTeamMatches, List<TeamMatchDto>>
    {
        public async Task<List<TeamMatchDto>> Handle(GetTeamMatches request, CancellationToken cancellationToken)
        {
            var (team, _) = await TeamGuard.LoadManaged(context, request.ClubId, request.UserId, request.TeamId, cancellationToken);
            return await TeamMatchRules.Read(context, request.ClubId, request.UserId, context.TeamMatches.Where(m => m.TeamId == team.Id), cancellationToken);
        }
    }
}

/// <summary>
/// Plans a match of a team (<paramref name="MatchId"/> <c>null</c>) or changes one. A home match books its courts with the play mode, one
/// booking per court, all or nothing: the normal booking rules hold (opening hours, closed and blocked courts, the play mode's courts), but not
/// the limits of the players, and the match replaces the bookings on its courts at that time. The sports director confirms that in the dry run
/// (<see cref="ConfirmedBookingIdsToRemove"/>); the players of the deleted bookings are told like for any overbooked booking. Changing the time,
/// courts or play mode books the courts again; a match that has started keeps them. The team gets a push.
/// </summary>
public record SaveTeamMatch(
    int ClubId,
    int UserId,
    int TeamId,
    int? MatchId,
    TeamMatch.MatchData Data,
    bool DryRun,
    IReadOnlyCollection<int> ConfirmedBookingIdsToRemove) : ICommand<SaveTeamMatchResult>
{
    public class Handler(AppDbContext context, IBookingDomainService bookingService, ITeamMatchPushNotifier pushNotifier) : IRequestHandler<SaveTeamMatch, SaveTeamMatchResult>
    {
        public async Task<SaveTeamMatchResult> Handle(SaveTeamMatch request, CancellationToken cancellationToken)
        {
            var (team, scope) = await TeamGuard.LoadManaged(context, request.ClubId, request.UserId, request.TeamId, cancellationToken);

            // Bookings of the club one after the other: the conflicts the sports director confirmed are the ones that are deleted
            await context.LockCourts(request.ClubId, cancellationToken);

            var region = await context.GetClubRegion(request.ClubId, cancellationToken);
            var season = await TeamGuard.LoadSeason(context, request.ClubId, team.SeasonId, cancellationToken);
            // Every court with its time, the match from the first court's start to the last court's end
            var data = request.Data.Normalized();
            var localStart = region.LocalDate(data.StartsAt);
            // A match may end at midnight: its last moment is still on the day it starts
            var localEnd = data.EndsAt is { } end ? region.LocalDate(end.AddTicks(-1)) : localStart;

            var now = DateTimeOffset.UtcNow;
            TeamMatch match;
            var rebook = true;
            var scheduleChanged = false;
            if (request.MatchId is { } matchId)
            {
                // With answers and lineup: a smaller lineup moves players to the substitutes, another day clears the answers
                match = await TeamMatchPlayRules.LoadWithPlayers(context, request.ClubId, team.Id, matchId, cancellationToken);
                rebook = match.BookingsDifferFrom(data);
                scheduleChanged = match.ScheduleDiffersFrom(data);
                if ((rebook || scheduleChanged) && match.StartsAt <= now)
                    throw new PreconditionException(TeamMatchErrorCode.TeamMatchStarted, "The match has started");

                var oldLocalDate = region.LocalDate(match.StartsAt);
                match.Update(data, localStart, localEnd, season.Period.From, season.Period.To);
                if (oldLocalDate != localStart)
                    match.ClearAnswers();
            }
            else
            {
                match = new TeamMatch(team, data, localStart, localEnd, season.Period.From, season.Period.To);
            }

            var courtErrors = new List<TeamMatchCourtErrorDto>();
            var conflicts = new List<TeamMatchConflictDto>();
            var newBookings = new List<Booking>();
            if (rebook && match.IsHome)
            {
                var courtIds = match.CourtIds;
                var intervals = courtIds.ToDictionary(id => id, id => new DateTimeOffsetInterval(match.TimeOf(id).From, match.TimeOf(id).To));
                var builder = await BookingContextBuilder.Load(context, match.PlayModeId!.Value, courtIds, [], request.UserId, intervals.Values.Distinct().ToList(), cancellationToken, userMayBookForPlayers: true);
                // The courts of the team's sport, when the club has any (a club with tennis and padel courts)
                var sportCourts = await context.Courts.Where(c => c.ClubId == request.ClubId && c.Sport == team.Sport).Select(c => c.Id).ToListAsync(cancellationToken);
                foreach (var courtId in courtIds)
                {
                    if (sportCourts.Count > 0 && !sportCourts.Contains(courtId))
                    {
                        courtErrors.Add(new TeamMatchCourtErrorDto(courtId, builder.Courts[courtId].Name, TeamMatchErrorCode.TeamMatchCourtOtherSport.ToString(), []));
                        continue;
                    }

                    var interval = intervals[courtId];
                    try
                    {
                        var bookingContext = await builder.BuildContext(courtId, interval, [], cancellationToken) with { IsTeamMatch = true };
                        // Its own interval: EF stores the interval as an owned value, which two bookings can't share
                        newBookings.Add(bookingService.BookCourt(bookingContext, new DateTimeOffsetInterval(interval.From, interval.To), region.TimeZoneId, null));
                    }
                    catch (PreconditionException exception)
                    {
                        courtErrors.Add(new TeamMatchCourtErrorDto(courtId, builder.Courts[courtId].Name, exception.ErrorCode ?? "", exception.ErrorDetails?.ToList() ?? []));
                    }
                }

                var found = new List<(int CourtId, TeamMatchConflictDto Conflict, string? OtherMatchTeam)>();
                foreach (var courtId in courtIds)
                    found.AddRange(await Conflicts(match.Id, [courtId], intervals[courtId], cancellationToken));
                // Another team's match is never replaced: the sports directors sort that out between them
                foreach (var other in found.Where(c => c.OtherMatchTeam is not null).DistinctBy(c => c.Conflict.CourtName))
                    courtErrors.Add(new TeamMatchCourtErrorDto(other.CourtId, other.Conflict.CourtName, TeamMatchErrorCode.TeamMatchCourtHasMatch.ToString(), [other.OtherMatchTeam!]));
                conflicts = found.Where(c => c.OtherMatchTeam is null).Select(c => c.Conflict).ToList();
            }

            if (request.DryRun)
                return new SaveTeamMatchResult { CourtErrors = courtErrors, BookingsToRemove = conflicts };

            if (courtErrors.Count > 0)
            {
                var first = courtErrors[0];
                throw new PreconditionException(TeamMatchErrorCode.TeamMatchCourtUnavailable, [first.CourtName], "A court of the match can't be booked");
            }

            if (conflicts.Any(c => !request.ConfirmedBookingIdsToRemove.Contains(c.BookingId)))
                throw new PreconditionException(TeamMatchErrorCode.TeamMatchHasConflictingBookings, [conflicts.Count.ToString()], "The match would delete bookings that were not confirmed");

            var isNew = request.MatchId is null;
            if (isNew)
            {
                context.TeamMatches.Add(match);
                // The id, for the bookings
                await context.SaveChangesAsync(cancellationToken);
            }

            if (rebook)
            {
                // The old courts first, so the new bookings don't see (and delete) them as conflicts
                var old = await context.Bookings.Where(b => b.TeamMatchId == match.Id).ToListAsync(cancellationToken);
                context.Bookings.RemoveRange(old);
                await context.SaveChangesAsync(cancellationToken);

                foreach (var booking in newBookings)
                    booking.MarkAsTeamMatch(team.Id, match.Id);
            }

            // The lineup stays on the courts: on the new bookings of a moved match, and on the old ones when a smaller lineup moved players to the substitutes
            var matchCourts = rebook
                ? newBookings
                : await context.Bookings.Include(b => b.Players).Where(b => b.TeamMatchId == match.Id).ToListAsync(cancellationToken);
            var courtOrder = await context.Courts.Where(c => c.ClubId == request.ClubId).ToDictionaryAsync(c => c.Id, c => c.SortOrder, cancellationToken);
            TeamMatchPlayRules.PlaceLineup(match, matchCourts, courtOrder);

            // Adding them deletes the confirmed conflicts and tells their players (DeleteIntersectingBookings)
            if (rebook)
                context.Bookings.AddRange(newBookings);

            await context.SaveChangesAsync(cancellationToken);

            if (isNew)
                await pushNotifier.MatchPlanned(match.Id, request.UserId, cancellationToken);
            else if (rebook || scheduleChanged)
                await pushNotifier.MatchChanged(match.Id, request.UserId, cancellationToken);

            return new SaveTeamMatchResult
            {
                Match = (await TeamMatchRules.Read(context, request.ClubId, request.UserId, context.TeamMatches.Where(m => m.Id == match.Id), cancellationToken)).Single(),
                CourtErrors = [],
                BookingsToRemove = conflicts,
            };
        }

        /// <summary>The bookings on the courts at that time that are not the match's own.</summary>
        private async Task<List<(int CourtId, TeamMatchConflictDto Conflict, string? OtherMatchTeam)>> Conflicts(int matchId, int[] courtIds, DateTimeOffsetInterval interval, CancellationToken cancellationToken)
        {
            var rows = await (
                from booking in context.Bookings
                join court in context.Courts on booking.CourtId equals court.Id
                join playMode in context.PlayModes on booking.PlayModeId equals playMode.Id
                where courtIds.Contains(booking.CourtId) && booking.Interval.Intersects(interval) && (booking.TeamMatchId == null || booking.TeamMatchId != matchId)
                orderby court.SortOrder, booking.Interval.From
                select new
                {
                    booking.Id,
                    booking.CourtId,
                    IsMatch = booking.TeamMatchId != null,
                    CourtName = court.Name,
                    booking.Interval.From,
                    booking.Interval.To,
                    Title = context.Teams.Where(t => t.Id == booking.TeamId).Select(t => t.Name).FirstOrDefault() ?? playMode.Name,
                    Players = (
                        from player in booking.Players
                        join member in context.ClubMembers on player.MemberId equals member.Id
                        join user in context.Users on member.UserId equals user.Id
                        select user.FullName).ToList(),
                }
            ).ToListAsync(cancellationToken);

            return rows.ConvertAll(r => (r.CourtId, new TeamMatchConflictDto(r.Id, r.CourtName, r.From, r.To, r.Title, r.Players), r.IsMatch ? r.Title : null));
        }
    }
}

/// <summary>Cancels a match that has not started: its courts are free again. The team gets a push.</summary>
public record CancelTeamMatch(int ClubId, int UserId, int TeamId, int MatchId) : ICommand
{
    public class Handler(AppDbContext context, ITeamMatchPushNotifier pushNotifier) : IRequestHandler<CancelTeamMatch>
    {
        public async Task<Unit> Handle(CancelTeamMatch request, CancellationToken cancellationToken)
        {
            var (team, _) = await TeamGuard.LoadManaged(context, request.ClubId, request.UserId, request.TeamId, cancellationToken);
            var match = await TeamMatchRules.Load(context, request.ClubId, team.Id, request.MatchId, cancellationToken);
            if (match.StartsAt <= DateTimeOffset.UtcNow)
                throw new PreconditionException(TeamMatchErrorCode.TeamMatchStarted, "The match has started");

            // No booking notice for the lineup players on the courts: the team push tells them (and everybody else in the team)
            var bookings = await context.Bookings.Where(b => b.TeamMatchId == match.Id).ToListAsync(cancellationToken);

            // Before it is gone: the push names the opponent and the time
            await pushNotifier.MatchCancelled(match.Id, request.UserId, cancellationToken);

            context.Bookings.RemoveRange(bookings);
            context.TeamMatches.Remove(match);
            await context.SaveChangesAsync(cancellationToken);
            return default;
        }
    }
}

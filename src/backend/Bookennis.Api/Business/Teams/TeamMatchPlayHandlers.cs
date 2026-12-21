using Bookennis.Api.Business.CourtSales;
using Bookennis.Api.Business.Clubs;
using Bookennis.Api.Business.Members;
using Bookennis.Api.Data;
using Bookennis.Api.Infrastructure.Exceptions;
using Bookennis.Domain.Exceptions;
using Bookennis.Domain.Teams;
using Bookennis.Shared.Controller.Teams;
using Microsoft.EntityFrameworkCore;
using DomainAnswer = Bookennis.Domain.Teams.TeamMatchAnswer;
using SharedAnswer = Bookennis.Shared.Controller.Teams.TeamMatchAnswer;

namespace Bookennis.Api.Business.Teams;

public enum TeamMatchPlayErrorCode
{
    /// <summary>Only members of the team (or their parents for them) say whether they can play.</summary>
    TeamMatchNotInTeam = 0,

    /// <summary>A player of the lineup must be an active member of the club.</summary>
    TeamMatchPlayerNotActive = 1,

    /// <summary>The lineup of a match that is long over can't be changed anymore.</summary>
    TeamMatchLineupClosed = 2,
}

public static class TeamMatchPlayRules
{
    /// <summary>Days after the start in which the captain can still correct the lineup (who really played counts in the statistics).</summary>
    public const int LineupDays = 7;

    /// <summary>The slot the planner and the booking grid use: "we're done" frees the court from the next one.</summary>
    public const int SlotMinutes = 30;

    public static async Task EnsureMayLead(AppDbContext context, int clubId, int userId, int teamId, CancellationToken cancellationToken)
    {
        if (!await TeamRights.MayBookPractice(context, clubId, userId, teamId, cancellationToken))
            throw new AccessDeniedException("Only the captain and the team managers lead the team on match day.");
    }

    public static async Task<TeamMatch> LoadWithPlayers(AppDbContext context, int clubId, int teamId, int matchId, CancellationToken cancellationToken)
        => await context.TeamMatches
               .Include(m => m.Availabilities)
               .Include(m => m.Lineup)
               .AsSplitQuery()
               .FirstOrDefaultAsync(m => m.Id == matchId && m.TeamId == teamId && m.ClubId == clubId, cancellationToken)
           ?? throw new Fusonic.Extensions.Common.Entities.EntityNotFoundException(typeof(TeamMatch), matchId);

    /// <summary>The start of the next slot of the club's clock at or after <paramref name="now"/> (15:20 → 15:30, 15:30 → 15:30).</summary>
    public static DateTimeOffset NextSlot(ClubRegion region, DateTimeOffset now)
    {
        var local = region.ToLocal(now);
        var date = DateOnly.FromDateTime(local);
        var minutes = local.Hour * 60 + local.Minute + (local.Second > 0 || local.Millisecond > 0 ? 1 : 0);
        var slot = (minutes + SlotMinutes - 1) / SlotMinutes * SlotMinutes;
        return slot >= 24 * 60
            ? region.StartOfDay(date.AddDays(1)).ToUniversalTime()
            : region.At(date, new TimeOnly(slot / 60, slot % 60)).ToUniversalTime();
    }

    /// <summary>The players of the lineup on the courts of the match: one after the other on the courts in their order (singles 1 on court 1, ...).</summary>
    public static void PlaceLineup(TeamMatch match, IReadOnlyList<Domain.Bookings.Booking> courts, IReadOnlyDictionary<int, int> courtOrder)
    {
        if (courts.Count == 0)
            return;

        var ordered = courts.OrderBy(b => courtOrder.GetValueOrDefault(b.CourtId, int.MaxValue)).ThenBy(b => b.CourtId).ToList();
        var players = match.LineupPlayers();
        for (var i = 0; i < ordered.Count; i++)
            ordered[i].SetMatchPlayers(players.Where((_, index) => index % ordered.Count == i));
    }
}

/// <summary>"Can you play?": a member of the team answers for a match that has not started, for themself or a child of their family. <c>null</c> takes it back.</summary>
public record AnswerTeamMatch(int ClubId, int UserId, int TeamId, int MatchId, int MemberId, SharedAnswer? Answer) : ICommand
{
    public class Handler(AppDbContext context) : IRequestHandler<AnswerTeamMatch>
    {
        public async Task<Unit> Handle(AnswerTeamMatch request, CancellationToken cancellationToken)
        {
            var own = await ActiveMembership.OwnAndChildMemberIds(context, request.ClubId, request.UserId, cancellationToken);
            if (!own.Contains(request.MemberId))
                throw new AccessDeniedException("Members answer for themselves and the children of their family.");

            var team = await TeamRights.LoadTeam(context, request.ClubId, request.TeamId, cancellationToken);
            if (!team.HasMember(request.MemberId))
                throw new PreconditionException(TeamMatchPlayErrorCode.TeamMatchNotInTeam, "Only members of the team answer");

            var match = await TeamMatchPlayRules.LoadWithPlayers(context, request.ClubId, team.Id, request.MatchId, cancellationToken);
            var now = DateTimeOffset.UtcNow;
            if (request.Answer is { } answer)
                match.Answer(request.MemberId, (DomainAnswer)answer, now);
            else if (match.HasStarted(now))
                throw new PreconditionException(TeamMatch.ErrorCode.TeamMatchAnswersClosed, "The match has started");
            else
                match.RemoveAnswer(request.MemberId);

            await context.SaveChangesAsync(cancellationToken);
            return default;
        }
    }
}

/// <summary>The roster with the answers and the lineup, for the captain and the managers.</summary>
public record GetTeamMatchLineup(int ClubId, int UserId, int TeamId, int MatchId) : IQuery<TeamMatchLineupDto>
{
    public class Handler(AppDbContext context) : IRequestHandler<GetTeamMatchLineup, TeamMatchLineupDto>
    {
        public async Task<TeamMatchLineupDto> Handle(GetTeamMatchLineup request, CancellationToken cancellationToken)
        {
            await TeamMatchPlayRules.EnsureMayLead(context, request.ClubId, request.UserId, request.TeamId, cancellationToken);
            var team = await TeamRights.LoadTeam(context, request.ClubId, request.TeamId, cancellationToken);
            var match = await TeamMatchPlayRules.LoadWithPlayers(context, request.ClubId, team.Id, request.MatchId, cancellationToken);
            var dto = (await TeamMatchRules.Read(context, request.ClubId, request.UserId, context.TeamMatches.Where(m => m.Id == match.Id), cancellationToken)).Single();

            var memberIds = team.Members.Select(m => m.MemberId).Concat(match.Lineup.Select(l => l.MemberId)).ToHashSet();
            var names = await (
                from member in context.ClubMembers
                join user in context.Users on member.UserId equals user.Id
                where memberIds.Contains(member.Id)
                select new { member.Id, user.FullName, user.LastName, user.FirstName }
            ).ToListAsync(cancellationToken);

            var answers = match.Availabilities.ToDictionary(a => a.MemberId, a => (SharedAnswer)a.Answer);
            return new TeamMatchLineupDto
            {
                Match = dto,
                Roster = names
                    .OrderBy(n => n.LastName).ThenBy(n => n.FirstName)
                    .Select(n => new TeamMatchRosterEntryDto(n.Id, n.FullName, team.HasMember(n.Id), answers.TryGetValue(n.Id, out var answer) ? answer : null))
                    .ToList(),
                Players = match.LineupPlayers(),
                Substitutes = match.Lineup.Where(l => l.IsSubstitute).OrderBy(l => l.Position).Select(l => l.MemberId).ToList(),
            };
        }
    }
}

/// <summary>
/// The captain (or a manager) sets the lineup: the players in order and the substitutes, any active member of the club (a player of another team
/// can step in). The players are put on the courts of a home match, so the match counts in their statistics when its play mode counts there.
/// Publishing shows it to the team and tells them (push to the whole team, parents included).
/// </summary>
public record SetTeamMatchLineup(int ClubId, int UserId, int TeamId, int MatchId, IReadOnlyList<int> Players, IReadOnlyList<int> Substitutes, bool Publish) : ICommand<TeamMatchDto>
{
    public class Handler(AppDbContext context, ITeamMatchPushNotifier pushNotifier) : IRequestHandler<SetTeamMatchLineup, TeamMatchDto>
    {
        public async Task<TeamMatchDto> Handle(SetTeamMatchLineup request, CancellationToken cancellationToken)
        {
            await TeamMatchPlayRules.EnsureMayLead(context, request.ClubId, request.UserId, request.TeamId, cancellationToken);
            // After a change of the match that books its courts again (SaveTeamMatch holds the same lock), so the players land on the current bookings
            await context.LockCourts(request.ClubId, cancellationToken);
            var match = await TeamMatchPlayRules.LoadWithPlayers(context, request.ClubId, request.TeamId, request.MatchId, cancellationToken);
            var now = DateTimeOffset.UtcNow;
            if (match.StartsAt < now.AddDays(-TeamMatchPlayRules.LineupDays))
                throw new PreconditionException(TeamMatchPlayErrorCode.TeamMatchLineupClosed, "The match is too long ago");

            // Who is already in the lineup stays, even when no longer active (the lineup of a past match is a record)
            var current = match.Lineup.Select(l => l.MemberId).ToHashSet();
            var newIds = request.Players.Concat(request.Substitutes).Distinct().Where(id => !current.Contains(id)).ToList();
            if (newIds.Count > 0)
            {
                var active = await ActiveMembership.ActiveMemberIds(context, request.ClubId, newIds, cancellationToken);
                if (newIds.Any(id => !active.Contains(id)))
                    throw new PreconditionException(TeamMatchPlayErrorCode.TeamMatchPlayerNotActive, "Only active members can play");
            }

            match.SetLineup(request.Players, request.Substitutes, request.Publish, now);

            var courts = await context.Bookings.Include(b => b.Players).Where(b => b.TeamMatchId == match.Id).ToListAsync(cancellationToken);
            var courtOrder = await context.Courts.Where(c => c.ClubId == request.ClubId).ToDictionaryAsync(c => c.Id, c => c.SortOrder, cancellationToken);
            TeamMatchPlayRules.PlaceLineup(match, courts, courtOrder);

            await context.SaveChangesAsync(cancellationToken);

            if (request.Publish)
                await pushNotifier.LineupPublished(match.Id, request.UserId, cancellationToken);

            return (await TeamMatchRules.Read(context, request.ClubId, request.UserId, context.TeamMatches.Where(m => m.Id == match.Id), cancellationToken)).Single();
        }
    }
}

/// <summary>
/// "We're done": the captain (or a manager) frees courts of a running home match from the next slot of the club's clock (30 minutes), so other
/// members can book them. Without courts: all courts of the match. The match ends with its last court.
/// </summary>
public record EndTeamMatchEarly(int ClubId, int UserId, int TeamId, int MatchId, IReadOnlyCollection<int> CourtIds) : ICommand<TeamMatchDto>
{
    public class Handler(AppDbContext context) : IRequestHandler<EndTeamMatchEarly, TeamMatchDto>
    {
        public async Task<TeamMatchDto> Handle(EndTeamMatchEarly request, CancellationToken cancellationToken)
        {
            await TeamMatchPlayRules.EnsureMayLead(context, request.ClubId, request.UserId, request.TeamId, cancellationToken);
            var match = await TeamMatchRules.Load(context, request.ClubId, request.TeamId, request.MatchId, cancellationToken);
            var now = DateTimeOffset.UtcNow;
            if (!match.IsRunning(now))
                throw new PreconditionException(TeamMatch.ErrorCode.TeamMatchNotRunning, "The match is not running");

            var region = await context.GetClubRegion(request.ClubId, cancellationToken);
            var end = TeamMatchPlayRules.NextSlot(region, now);

            var courts = await context.Bookings.Where(b => b.TeamMatchId == match.Id).ToListAsync(cancellationToken);
            foreach (var booking in courts.Where(b => request.CourtIds.Count == 0 || request.CourtIds.Contains(b.CourtId)))
                booking.EndMatchEarly(end);

            match.EndEarly(request.CourtIds, end, now);

            await context.SaveChangesAsync(cancellationToken);
            return (await TeamMatchRules.Read(context, request.ClubId, request.UserId, context.TeamMatches.Where(m => m.Id == match.Id), cancellationToken)).Single();
        }
    }
}

/// <summary>
/// The matches of all teams of the club from <paramref name="From"/> to <paramref name="To"/> (local dates, at most 31 days): the overview every member
/// sees, home and away, with the published lineups. <paramref name="WithNames"/> <c>false</c> for members who are not active.
/// </summary>
public record GetClubTeamMatches(int ClubId, int UserId, DateOnly From, DateOnly To, bool WithNames) : IQuery<List<TeamMatchDto>>
{
    public const int MaxDays = 31;

    public class Handler(AppDbContext context) : IRequestHandler<GetClubTeamMatches, List<TeamMatchDto>>
    {
        public async Task<List<TeamMatchDto>> Handle(GetClubTeamMatches request, CancellationToken cancellationToken)
        {
            var to = request.To < request.From ? request.From : request.To;
            if (to.DayNumber - request.From.DayNumber >= MaxDays)
                to = request.From.AddDays(MaxDays - 1);

            var region = await context.GetClubRegion(request.ClubId, cancellationToken);
            var start = region.StartOfDay(request.From).ToUniversalTime();
            var end = region.StartOfDay(to.AddDays(1)).ToUniversalTime();

            return await TeamMatchRules.Read(
                context,
                request.ClubId,
                request.UserId,
                context.TeamMatches.Where(m => m.ClubId == request.ClubId && m.StartsAt >= start && m.StartsAt < end),
                cancellationToken,
                request.WithNames);
        }
    }
}

/// <summary>
/// One match of the club, as the overview shows it (the detail view of the overview and of a match court's booking). <c>null</c> when the club has
/// no such match. <paramref name="WithNames"/> <c>false</c> for members who are not active.
/// </summary>
public record GetClubTeamMatch(int ClubId, int UserId, int MatchId, bool WithNames) : IQuery<TeamMatchDto?>
{
    public class Handler(AppDbContext context) : IRequestHandler<GetClubTeamMatch, TeamMatchDto?>
    {
        public async Task<TeamMatchDto?> Handle(GetClubTeamMatch request, CancellationToken cancellationToken)
            => (await TeamMatchRules.Read(
                context,
                request.ClubId,
                request.UserId,
                context.TeamMatches.Where(m => m.ClubId == request.ClubId && m.Id == request.MatchId),
                cancellationToken,
                request.WithNames)).SingleOrDefault();
    }
}

/// <summary>
/// Reminds the members of a team who have not said whether they can play, <see cref="LeadTime"/> before a match. Every match once; not for matches
/// planned on shorter notice (the team just got the push about it). Runs with the club event reminders.
/// </summary>
public record SendTeamMatchReminders : ICommand
{
    public static readonly TimeSpan LeadTime = TimeSpan.FromDays(5);

    private const long RunLockKey = 0x544D52454DL << 24; // "TMREM"

    public class Handler(AppDbContext context, ITeamMatchPushNotifier notifier, ILogger<SendTeamMatchReminders> logger) : IRequestHandler<SendTeamMatchReminders>
    {
        public async Task<Unit> Handle(SendTeamMatchReminders request, CancellationToken cancellationToken)
        {
            await context.Database.ExecuteSqlAsync($"SELECT pg_advisory_xact_lock({RunLockKey})", cancellationToken);

            var now = DateTimeOffset.UtcNow;
            var until = now.Add(LeadTime);
            var due = await context.TeamMatches
                .IgnoreQueryFilters()
                .Where(m => m.AvailabilityReminderSentAt == null && m.StartsAt > now && m.StartsAt <= until)
                .Where(m => context.Clubs.IgnoreQueryFilters().Any(c => c.Id == m.ClubId && c.DeactivatedAt == null))
                .OrderBy(m => m.StartsAt)
                .ToListAsync(cancellationToken);

            // Marked first: a push that fails is not sent again every quarter of an hour, and doesn't keep the others from going out
            foreach (var match in due)
                match.MarkAvailabilityReminderSent(now);
            await context.SaveChangesAsync(cancellationToken);

            foreach (var match in due.Where(m => m.Metadata.Created <= m.StartsAt.UtcDateTime - LeadTime))
            {
                try
                {
                    await notifier.AnswerReminder(match.Id, cancellationToken);
                }
                catch (Exception exception) when (exception is not OperationCanceledException)
                {
                    logger.LogError(exception, "The answer reminder for team match {MatchId} failed", match.Id);
                }
            }

            return default;
        }
    }
}

/// <summary>Entry point of the recurring Hangfire job.</summary>
public class TeamMatchReminderJob(IMediator mediator)
{
    public const string JobId = "team-match-reminders";
    public const string Schedule = "*/15 * * * *";

    public Task Run() => mediator.Send(new SendTeamMatchReminders());
}

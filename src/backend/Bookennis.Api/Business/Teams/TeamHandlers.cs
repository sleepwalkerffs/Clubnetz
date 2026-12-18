using Bookennis.Api.Business.Bookings;
using Bookennis.Api.Business.Members;
using Bookennis.Api.Business.Shared;
using Bookennis.Api.Data;
using Bookennis.Api.Infrastructure.Exceptions;
using Bookennis.Domain.Clubs;
using Bookennis.Domain.Courts;
using Bookennis.Domain.Exceptions;
using Bookennis.Domain.Teams;
using Bookennis.Shared.Controller.Teams;
using Fusonic.Extensions.Common.Entities;
using Microsoft.EntityFrameworkCore;
using SharedGender = Bookennis.Shared.Controller.Shared.Gender;

namespace Bookennis.Api.Business.Teams;

/// <summary>Errors of the team commands that are not rules of the <see cref="Team"/> itself.</summary>
public enum TeamErrorCode
{
    /// <summary>A member to put into a team is not enrolled in the team's season for its sport.</summary>
    TeamMemberNotEnrolled = 0,

    /// <summary>Only youth teams can be managed with the permission "manage youth teams".</summary>
    TeamOnlyYouthAllowed = 1,

    /// <summary>The team has upcoming practices; deleting it cancels them, which has to be confirmed.</summary>
    TeamHasUpcomingPractices = 2,

    TeamsAlreadyInSeason = 3,
    NoTeamsToCopy = 4,

    /// <summary>The two teams belong to different seasons.</summary>
    TeamsInDifferentSeasons = 5,

    /// <summary>The season already has a team with this name.</summary>
    TeamNameTaken = 6,
}

/// <summary>The checks every team command starts with.</summary>
internal static class TeamGuard
{
    /// <summary>Team names are unique in a season (ignoring case), so "Herren 1" means one team.</summary>
    public static async Task EnsureNameFree(AppDbContext context, int clubId, int seasonId, string name, int? exceptTeamId, CancellationToken cancellationToken)
    {
        var pattern = Accounting.AccountingMasterDataExtensions.LikePattern((name ?? "").Trim());
        if (await context.Teams.AnyAsync(t => t.ClubId == clubId && t.SeasonId == seasonId && t.Id != exceptTeamId && EF.Functions.ILike(t.Name, pattern), cancellationToken))
            throw new PreconditionException(TeamErrorCode.TeamNameTaken, [name!.Trim()], "The season already has a team with this name");
    }

    /// <summary>The scope of the user, or <see cref="AccessDeniedException"/> when they may not manage teams at all.</summary>
    public static async Task<TeamManageScope> EnsureManager(AppDbContext context, int clubId, int userId, CancellationToken cancellationToken)
    {
        var scope = await TeamRights.ManageScope(context, clubId, userId, cancellationToken);
        return scope == TeamManageScope.None ? throw new AccessDeniedException("The user may not manage teams.") : scope;
    }

    /// <summary>Loads the team and checks that the user may change it.</summary>
    public static async Task<(Team Team, TeamManageScope Scope)> LoadManaged(AppDbContext context, int clubId, int userId, int teamId, CancellationToken cancellationToken)
    {
        var scope = await EnsureManager(context, clubId, userId, cancellationToken);
        var team = await TeamRights.LoadTeam(context, clubId, teamId, cancellationToken);
        if (!scope.Covers(team.IsYouth))
            throw new AccessDeniedException("The user may only manage youth teams.");

        return (team, scope);
    }

    /// <summary>A youth manager can't make a team that is not a youth team (and can't take the youth flag away).</summary>
    public static void EnsureMayHave(TeamManageScope scope, bool isYouth)
    {
        if (!scope.Covers(isYouth))
            throw new PreconditionException(TeamErrorCode.TeamOnlyYouthAllowed, "Only youth teams can be managed");
    }

    public static async Task<Season> LoadSeason(AppDbContext context, int clubId, int seasonId, CancellationToken cancellationToken)
        => await context.Seasons.FirstOrDefaultAsync(s => s.Id == seasonId && s.ClubId == clubId, cancellationToken)
           ?? throw new EntityNotFoundException(typeof(Season), seasonId);

    /// <summary>The members of the list that are enrolled in the season for the sport (an enrollment without sports covers every sport).</summary>
    public static async Task<HashSet<int>> EnrolledFor(AppDbContext context, int clubId, int seasonId, Sport sport, IReadOnlyCollection<int> memberIds, CancellationToken cancellationToken)
    {
        var enrollments = await (
            from enrollment in context.MemberSeasons
            join member in context.ClubMembers on enrollment.MemberId equals member.Id
            where enrollment.SeasonId == seasonId && member.ClubId == clubId && memberIds.Contains(member.Id)
            select new { member.Id, enrollment.Sports }
        ).ToListAsync(cancellationToken);

        return enrollments.Where(e => Sports.Covers(e.Sports, sport)).Select(e => e.Id).ToHashSet();
    }

    public static async Task EnsureEnrolled(AppDbContext context, int clubId, Team team, IReadOnlyCollection<int> memberIds, CancellationToken cancellationToken)
    {
        var enrolled = await EnrolledFor(context, clubId, team.SeasonId, team.Sport, memberIds, cancellationToken);
        if (memberIds.Any(id => !enrolled.Contains(id)))
            throw new PreconditionException(TeamErrorCode.TeamMemberNotEnrolled, "Only members enrolled in the season can be in a team");
    }
}

internal static class TeamMapper
{
    public static TeamDto ToDto(Team team, TeamManageScope scope) => new()
    {
        Id = team.Id,
        SeasonId = team.SeasonId,
        Name = team.Name,
        Sport = team.Sport.ToDto(),
        IsYouth = team.IsYouth,
        SortOrder = team.SortOrder,
        CaptainMemberId = team.CaptainMemberId,
        MemberIds = team.Members.Select(m => m.MemberId).ToList(),
        PracticeWindows = team.PracticeWindows.OrderBy(w => w.From).Select(ToDto).ToList(),
        CanManage = scope.Covers(team.IsYouth),
    };

    public static PracticeWindowDto ToDto(TeamPracticeWindow window) => new()
    {
        From = window.From,
        To = window.To,
        MinutesPerWeek = window.MinutesPerWeek,
        PlayModeId = window.PlayModeId,
        ExcludePrimeTime = window.ExcludePrimeTime,
        CourtIds = window.CourtIds.ToList(),
    };
}

/// <summary>The teams page of a season: teams, the members that can be put into teams, and what the forms need.</summary>
public record GetTeamsBoard(int ClubId, int UserId, int SeasonId) : IQuery<TeamsBoardDto>
{
    public class Handler(AppDbContext context) : IRequestHandler<GetTeamsBoard, TeamsBoardDto>
    {
        public async Task<TeamsBoardDto> Handle(GetTeamsBoard request, CancellationToken cancellationToken)
        {
            var scope = await TeamGuard.EnsureManager(context, request.ClubId, request.UserId, cancellationToken);
            var season = await TeamGuard.LoadSeason(context, request.ClubId, request.SeasonId, cancellationToken);

            var teams = await context.Teams
                .Include(t => t.Members)
                .Include(t => t.PracticeWindows)
                .AsSplitQuery()
                .Where(t => t.ClubId == request.ClubId && t.SeasonId == request.SeasonId)
                .OrderBy(t => t.SortOrder).ThenBy(t => t.Id)
                .ToListAsync(cancellationToken);

            // Enrolled in the season, plus members of a team whose enrollment was taken back later (they are still shown in their team)
            var inTeams = teams.SelectMany(t => t.Members).Select(m => m.MemberId).Distinct().ToList();
            var candidates = await (
                from member in context.ClubMembers
                join user in context.Users on member.UserId equals user.Id
                where member.ClubId == request.ClubId
                    && (context.MemberSeasons.Any(ms => ms.MemberId == member.Id && ms.SeasonId == request.SeasonId) || inTeams.Contains(member.Id))
                orderby user.LastName, user.FirstName
                select new
                {
                    member.Id,
                    user.FirstName,
                    user.LastName,
                    user.Gender,
                    user.Birthday,
                    Sports = context.MemberSeasons.Where(ms => ms.MemberId == member.Id && ms.SeasonId == request.SeasonId).Select(ms => ms.Sports).FirstOrDefault(),
                }
            ).ToListAsync(cancellationToken);

            var sports = await context.OrderedClubSports(request.ClubId, cancellationToken);
            var playModes = await context.PlayModes
                .Where(p => p.ClubId == request.ClubId)
                .OrderBy(p => p.Name)
                .Select(p => new { p.Id, p.Name, p.Color, p.CountsInStatistics })
                .ToListAsync(cancellationToken);
            var courts = await context.Courts
                .Where(c => c.ClubId == request.ClubId)
                .OrderBy(c => c.Name)
                .Select(c => new TeamCourtDto(c.Id, c.Name, (Bookennis.Shared.Controller.Shared.Sport)c.Sport))
                .ToListAsync(cancellationToken);
            var seasonsWithTeams = await context.Seasons
                .Where(s => s.ClubId == request.ClubId && s.Period.From < season.Period.From && context.Teams.Any(t => t.SeasonId == s.Id))
                .OrderByDescending(s => s.Period.From)
                .Select(s => new TeamSeasonDto(s.Id, s.Period.From, s.Period.To))
                .ToListAsync(cancellationToken);

            return new TeamsBoardDto
            {
                SeasonId = request.SeasonId,
                CanManageAll = scope == TeamManageScope.All,
                Teams = teams.ConvertAll(t => TeamMapper.ToDto(t, scope)),
                Candidates = candidates.ConvertAll(c => new TeamCandidateDto
                {
                    MemberId = c.Id,
                    FirstName = c.FirstName,
                    LastName = c.LastName,
                    Gender = (SharedGender)c.Gender,
                    BirthYear = c.Birthday.Year,
                    Sports = (c.Sports ?? []).Select(s => s.ToDto()).ToList(),
                }),
                Sports = sports.ConvertAll(s => s.ToDto()),
                PlayModes = playModes.ConvertAll(p => new TeamPlayModeDto(p.Id, p.Name, p.Color.ToArgb(), p.CountsInStatistics)),
                Courts = courts,
                SeasonsWithTeams = seasonsWithTeams,
            };
        }
    }
}

public record CreateTeam(int ClubId, int UserId, int SeasonId, string Name, Sport Sport, bool IsYouth) : ICommand<TeamDto>
{
    public class Handler(AppDbContext context) : IRequestHandler<CreateTeam, TeamDto>
    {
        public async Task<TeamDto> Handle(CreateTeam request, CancellationToken cancellationToken)
        {
            var scope = await TeamGuard.EnsureManager(context, request.ClubId, request.UserId, cancellationToken);
            TeamGuard.EnsureMayHave(scope, request.IsYouth);
            await TeamGuard.LoadSeason(context, request.ClubId, request.SeasonId, cancellationToken);
            await TeamGuard.EnsureNameFree(context, request.ClubId, request.SeasonId, request.Name, null, cancellationToken);

            var nextOrder = await context.Teams
                .Where(t => t.ClubId == request.ClubId && t.SeasonId == request.SeasonId)
                .Select(t => (int?)t.SortOrder)
                .MaxAsync(cancellationToken) ?? -1;

            var team = context.Teams.Add(new Team(request.ClubId, request.SeasonId, request.Name, request.Sport, request.IsYouth, nextOrder + 1)).Entity;
            await context.SaveChangesAsync(cancellationToken);
            return TeamMapper.ToDto(team, scope);
        }
    }
}

public record UpdateTeam(int ClubId, int UserId, int TeamId, string Name, Sport Sport, bool IsYouth) : ICommand<TeamDto>
{
    public class Handler(AppDbContext context) : IRequestHandler<UpdateTeam, TeamDto>
    {
        public async Task<TeamDto> Handle(UpdateTeam request, CancellationToken cancellationToken)
        {
            var (team, scope) = await TeamGuard.LoadManaged(context, request.ClubId, request.UserId, request.TeamId, cancellationToken);
            TeamGuard.EnsureMayHave(scope, request.IsYouth);
            await TeamGuard.EnsureNameFree(context, request.ClubId, team.SeasonId, request.Name, team.Id, cancellationToken);

            // The members are enrolled for the sport of the team: another sport must not take members along who can't play it
            if (request.Sport != team.Sport)
            {
                var enrolled = await TeamGuard.EnrolledFor(context, request.ClubId, team.SeasonId, request.Sport, team.Members.Select(m => m.MemberId).ToList(), cancellationToken);
                if (team.Members.Any(m => !enrolled.Contains(m.MemberId)))
                    throw new PreconditionException(TeamErrorCode.TeamMemberNotEnrolled, "Only members enrolled in the season can be in a team");
            }

            team.Update(request.Name, request.Sport, request.IsYouth);
            await context.SaveChangesAsync(cancellationToken);
            return TeamMapper.ToDto(team, scope);
        }
    }
}

/// <summary>
/// Deletes the team. Its upcoming practices and matches are cancelled with it (players are told like for any deleted booking), which the caller
/// confirms with <c>CancelUpcomingPractices</c>; past practices and matches stay as bookings for the statistics.
/// </summary>
public record DeleteTeam(int ClubId, int UserId, int TeamId, bool CancelUpcomingPractices) : ICommand<DeleteTeamResult>
{
    public class Handler(AppDbContext context, IMediator mediator) : IRequestHandler<DeleteTeam, DeleteTeamResult>
    {
        public async Task<DeleteTeamResult> Handle(DeleteTeam request, CancellationToken cancellationToken)
        {
            var (team, _) = await TeamGuard.LoadManaged(context, request.ClubId, request.UserId, request.TeamId, cancellationToken);

            var now = DateTimeOffset.UtcNow;
            // One practice can use several courts at once (one booking each): it is cancelled as a whole
            var upcoming = (await context.Bookings
                    .Where(b => b.TeamId == team.Id && b.TeamMatchId == null && b.Interval.From > now)
                    .Select(b => new { b.Id, b.Interval.From, b.Interval.To })
                    .ToListAsync(cancellationToken))
                .GroupBy(b => (b.From, b.To))
                .Select(g => g.Min(b => b.Id))
                .ToList();

            var upcomingMatches = await context.TeamMatches
                .Where(m => m.TeamId == team.Id && m.StartsAt > now)
                .Select(m => m.Id)
                .ToListAsync(cancellationToken);

            if (upcoming.Count + upcomingMatches.Count > 0 && !request.CancelUpcomingPractices)
                throw new PreconditionException(TeamErrorCode.TeamHasUpcomingPractices, [upcoming.Count.ToString(), upcomingMatches.Count.ToString()], "The team has upcoming practices or matches");

            foreach (var bookingId in upcoming)
                await mediator.Send(new CancelTeamPractice(request.ClubId, request.UserId, team.Id, bookingId), cancellationToken);
            foreach (var matchId in upcomingMatches)
                await mediator.Send(new CancelTeamMatch(request.ClubId, request.UserId, team.Id, matchId), cancellationToken);

            context.Teams.Remove(team);
            await context.SaveChangesAsync(cancellationToken);
            return new DeleteTeamResult { PracticesCancelled = upcoming.Count, MatchesCancelled = upcomingMatches.Count };
        }
    }
}

/// <summary>Puts members into the team; members already in it are skipped. They must be enrolled in the team's season for its sport.</summary>
public record AddTeamMembers(int ClubId, int UserId, int TeamId, IReadOnlyCollection<int> MemberIds) : ICommand<TeamDto>
{
    public class Handler(AppDbContext context) : IRequestHandler<AddTeamMembers, TeamDto>
    {
        public async Task<TeamDto> Handle(AddTeamMembers request, CancellationToken cancellationToken)
        {
            var (team, scope) = await TeamGuard.LoadManaged(context, request.ClubId, request.UserId, request.TeamId, cancellationToken);
            var newIds = request.MemberIds.Distinct().Where(id => !team.HasMember(id)).ToList();
            await TeamGuard.EnsureEnrolled(context, request.ClubId, team, newIds, cancellationToken);

            team.AddMembers(newIds);
            await context.SaveChangesAsync(cancellationToken);
            return TeamMapper.ToDto(team, scope);
        }
    }
}

/// <summary>Takes a member out of the team. A captain who leaves is no longer captain.</summary>
public record RemoveTeamMember(int ClubId, int UserId, int TeamId, int MemberId) : ICommand<TeamDto>
{
    public class Handler(AppDbContext context) : IRequestHandler<RemoveTeamMember, TeamDto>
    {
        public async Task<TeamDto> Handle(RemoveTeamMember request, CancellationToken cancellationToken)
        {
            var (team, scope) = await TeamGuard.LoadManaged(context, request.ClubId, request.UserId, request.TeamId, cancellationToken);
            team.RemoveMember(request.MemberId);
            await context.SaveChangesAsync(cancellationToken);
            return TeamMapper.ToDto(team, scope);
        }
    }
}

/// <summary>
/// Moves a member to another team of the same season. The captaincy does not move along: a captain who is moved leaves the old team without
/// a captain, and the new team keeps its own captain.
/// </summary>
public record MoveTeamMember(int ClubId, int UserId, int FromTeamId, int ToTeamId, int MemberId) : ICommand<List<TeamDto>>
{
    public class Handler(AppDbContext context) : IRequestHandler<MoveTeamMember, List<TeamDto>>
    {
        public async Task<List<TeamDto>> Handle(MoveTeamMember request, CancellationToken cancellationToken)
        {
            var (from, scope) = await TeamGuard.LoadManaged(context, request.ClubId, request.UserId, request.FromTeamId, cancellationToken);
            if (request.FromTeamId == request.ToTeamId)
                return [TeamMapper.ToDto(from, scope)];

            var (to, _) = await TeamGuard.LoadManaged(context, request.ClubId, request.UserId, request.ToTeamId, cancellationToken);

            if (from.SeasonId != to.SeasonId)
                throw new PreconditionException(TeamErrorCode.TeamsInDifferentSeasons, "Members can only be moved between teams of one season");

            if (!to.HasMember(request.MemberId))
            {
                await TeamGuard.EnsureEnrolled(context, request.ClubId, to, [request.MemberId], cancellationToken);
                to.AddMembers([request.MemberId]);
            }

            from.RemoveMember(request.MemberId);
            await context.SaveChangesAsync(cancellationToken);
            return [TeamMapper.ToDto(from, scope), TeamMapper.ToDto(to, scope)];
        }
    }
}

public record SetTeamCaptain(int ClubId, int UserId, int TeamId, int? MemberId) : ICommand<TeamDto>
{
    public class Handler(AppDbContext context) : IRequestHandler<SetTeamCaptain, TeamDto>
    {
        public async Task<TeamDto> Handle(SetTeamCaptain request, CancellationToken cancellationToken)
        {
            var (team, scope) = await TeamGuard.LoadManaged(context, request.ClubId, request.UserId, request.TeamId, cancellationToken);
            team.SetCaptain(request.MemberId);
            await context.SaveChangesAsync(cancellationToken);
            return TeamMapper.ToDto(team, scope);
        }
    }
}

/// <summary>Replaces the practice time of the team. Practices already booked are kept.</summary>
public record SetTeamPracticeWindows(int ClubId, int UserId, int TeamId, IReadOnlyCollection<PracticeWindowData> Windows) : ICommand<TeamDto>
{
    public class Handler(AppDbContext context) : IRequestHandler<SetTeamPracticeWindows, TeamDto>
    {
        public async Task<TeamDto> Handle(SetTeamPracticeWindows request, CancellationToken cancellationToken)
        {
            var (team, scope) = await TeamGuard.LoadManaged(context, request.ClubId, request.UserId, request.TeamId, cancellationToken);
            var season = await TeamGuard.LoadSeason(context, request.ClubId, team.SeasonId, cancellationToken);

            var playModeIds = request.Windows.Select(w => w.PlayModeId).Distinct().ToList();
            var knownPlayModes = await context.PlayModes.CountAsync(p => p.ClubId == request.ClubId && playModeIds.Contains(p.Id), cancellationToken);
            if (knownPlayModes != playModeIds.Count)
                throw new EntityNotFoundException(typeof(PlayMode));

            var courtIds = request.Windows.SelectMany(w => w.CourtIds).Distinct().ToList();
            var knownCourts = await context.Courts.CountAsync(c => c.ClubId == request.ClubId && courtIds.Contains(c.Id), cancellationToken);
            if (knownCourts != courtIds.Count)
                throw new EntityNotFoundException(typeof(Court));

            team.SetPracticeWindows(request.Windows, season.Period.From, season.Period.To);
            await context.SaveChangesAsync(cancellationToken);
            return TeamMapper.ToDto(team, scope);
        }
    }
}

/// <summary>
/// "Copy last season's teams": every team of the source season the caller may manage is copied into the target season, which must have
/// no teams yet. Members who are not enrolled in the target season for the team's sport are left out (and listed); the captain is kept when
/// they are still in the team; practice windows move by the distance of the season starts.
/// </summary>
public record CopyTeams(int ClubId, int UserId, int SourceSeasonId, int TargetSeasonId) : ICommand<CopyTeamsResult>
{
    public class Handler(AppDbContext context) : IRequestHandler<CopyTeams, CopyTeamsResult>
    {
        public async Task<CopyTeamsResult> Handle(CopyTeams request, CancellationToken cancellationToken)
        {
            var scope = await TeamGuard.EnsureManager(context, request.ClubId, request.UserId, cancellationToken);
            var source = await TeamGuard.LoadSeason(context, request.ClubId, request.SourceSeasonId, cancellationToken);
            var target = await TeamGuard.LoadSeason(context, request.ClubId, request.TargetSeasonId, cancellationToken);

            // Youth and the other teams are copied on their own (the youth sports director may copy only the youth teams first)
            var groupsInTarget = await context.Teams
                .Where(t => t.ClubId == request.ClubId && t.SeasonId == target.Id)
                .Select(t => t.IsYouth)
                .Distinct()
                .ToListAsync(cancellationToken);

            var teams = (await context.Teams
                    .Include(t => t.Members)
                    .Include(t => t.PracticeWindows)
                    .AsSplitQuery()
                    .Where(t => t.ClubId == request.ClubId && t.SeasonId == source.Id)
                    .OrderBy(t => t.SortOrder).ThenBy(t => t.Id)
                    .ToListAsync(cancellationToken))
                .Where(t => scope.Covers(t.IsYouth))
                .ToList();

            if (teams.Count == 0)
                throw new PreconditionException(TeamErrorCode.NoTeamsToCopy, "The season has no teams to copy");

            teams = teams.Where(t => !groupsInTarget.Contains(t.IsYouth)).ToList();
            if (teams.Count == 0)
                throw new PreconditionException(TeamErrorCode.TeamsAlreadyInSeason, "The season already has these teams");

            var shift = target.Period.From.DayNumber - source.Period.From.DayNumber;
            var skipped = new HashSet<int>();
            foreach (var team in teams)
            {
                var memberIds = team.Members.Select(m => m.MemberId).ToList();
                var enrolled = await TeamGuard.EnrolledFor(context, request.ClubId, target.Id, team.Sport, memberIds, cancellationToken);
                skipped.UnionWith(memberIds.Where(id => !enrolled.Contains(id)));
                context.Teams.Add(team.CopyTo(target.Id, enrolled, shift, target.Period.From, target.Period.To));
            }

            await context.SaveChangesAsync(cancellationToken);

            var skippedNames = await (
                from member in context.ClubMembers
                join user in context.Users on member.UserId equals user.Id
                where skipped.Contains(member.Id)
                orderby user.LastName, user.FirstName
                select user.FullName
            ).ToListAsync(cancellationToken);

            return new CopyTeamsResult { TeamsCopied = teams.Count, MembersSkipped = skippedNames };
        }
    }
}

/// <summary>The order of the teams of a season (e.g. Herren 1 before Herren 2). Only who manages every team changes it.</summary>
public record ReorderTeams(int ClubId, int UserId, IReadOnlyList<int> TeamIds) : ICommand
{
    public class Handler(AppDbContext context) : IRequestHandler<ReorderTeams>
    {
        public async Task<Unit> Handle(ReorderTeams request, CancellationToken cancellationToken)
        {
            var scope = await TeamGuard.EnsureManager(context, request.ClubId, request.UserId, cancellationToken);
            if (scope != TeamManageScope.All)
                throw new AccessDeniedException("Only who manages every team changes their order.");

            var ids = request.TeamIds.ToList();
            var teams = await context.Teams.Where(t => t.ClubId == request.ClubId && ids.Contains(t.Id)).ToListAsync(cancellationToken);
            if (teams.Count != ids.Distinct().Count())
                throw new EntityNotFoundException(typeof(Team));

            foreach (var team in teams)
                team.MoveTo(ids.IndexOf(team.Id));

            await context.SaveChangesAsync(cancellationToken);
            return default;
        }
    }
}

using Bookennis.Api.Business.Members;
using Bookennis.Api.Business.Permissions;
using Bookennis.Api.Data;
using Bookennis.Domain.Members;
using Bookennis.Domain.Permissions;
using Bookennis.Domain.Teams;
using Fusonic.Extensions.Common.Entities;
using Microsoft.EntityFrameworkCore;

namespace Bookennis.Api.Business.Teams;

/// <summary>Which teams a user may manage.</summary>
public enum TeamManageScope
{
    None = 0,

    /// <summary>Only youth teams (<see cref="Permission.YouthTeamsManage"/>, by default the youth sports director).</summary>
    Youth = 1,

    /// <summary>Every team (<see cref="Permission.TeamsManage"/>, by default the sports director; the admin always).</summary>
    All = 2,
}

/// <summary>
/// The one place that decides who may manage teams and who may book their practice. The policies (<c>TeamManager</c>, <c>ManagesTeam</c>,
/// <c>BooksTeamPractice</c>) and the handlers both ask here, so a rule is never written twice.
/// </summary>
public static class TeamRights
{
    /// <summary>
    /// The teams the user may manage: every team with <see cref="Permission.TeamsManage"/>, youth teams with <see cref="Permission.YouthTeamsManage"/>.
    /// The admin always has both. An application administrator without a member of the club (support mode) manages everything.
    /// </summary>
    public static async Task<TeamManageScope> ManageScope(AppDbContext context, int clubId, int userId, CancellationToken cancellationToken)
    {
        var member = await context.ClubMembers
            .Where(m => m.UserId == userId && m.ClubId == clubId)
            .Select(m => new { m.Id, m.UserRoles })
            .FirstOrDefaultAsync(cancellationToken);

        if (member is null)
        {
            var administrator = (int)Bookennis.Domain.User.UserRoles.Administrator;
            return await context.UserRoles.AnyAsync(ur => ur.UserId == userId && ur.RoleId == administrator, cancellationToken)
                ? TeamManageScope.All
                : TeamManageScope.None;
        }

        if (await PermissionEvaluator.Has(context, clubId, member.Id, member.UserRoles, Permission.TeamsManage, null, null, cancellationToken))
            return TeamManageScope.All;

        if (await PermissionEvaluator.Has(context, clubId, member.Id, member.UserRoles, Permission.YouthTeamsManage, null, null, cancellationToken))
            return TeamManageScope.Youth;

        return TeamManageScope.None;
    }

    public static bool Covers(this TeamManageScope scope, bool isYouthTeam)
        => scope == TeamManageScope.All || (scope == TeamManageScope.Youth && isYouthTeam);

    /// <summary>Whether the user may change the team (members, captain, practice time, delete it).</summary>
    public static async Task<bool> MayManage(AppDbContext context, int clubId, int userId, int teamId, CancellationToken cancellationToken)
    {
        var isYouth = await context.Teams
            .Where(t => t.Id == teamId && t.ClubId == clubId)
            .Select(t => (bool?)t.IsYouth)
            .FirstOrDefaultAsync(cancellationToken);

        return isYouth is not null && (await ManageScope(context, clubId, userId, cancellationToken)).Covers(isYouth.Value);
    }

    /// <summary>Whether the user or a child of their family is in a team of the active season (the menu shows "My teams" then).</summary>
    public static async Task<bool> IsInTeamThisSeason(AppDbContext context, int clubId, int userId, CancellationToken cancellationToken)
    {
        var season = await context.GetActiveSeason(clubId, cancellationToken);
        if (season is null)
            return false;

        var own = await ActiveMembership.OwnAndChildMemberIds(context, clubId, userId, cancellationToken);
        return own.Count > 0
               && await context.TeamMembers.AnyAsync(m => own.Contains(m.MemberId) && context.Teams.Any(t => t.Id == m.TeamId && t.ClubId == clubId && t.SeasonId == season.Id), cancellationToken);
    }

    /// <summary>Whether the club has teams in the active season (the menu shows the match overview then).</summary>
    public static async Task<bool> ClubHasTeamsThisSeason(AppDbContext context, int clubId, CancellationToken cancellationToken)
    {
        var season = await context.GetActiveSeason(clubId, cancellationToken);
        return season is not null && await context.Teams.AnyAsync(t => t.ClubId == clubId && t.SeasonId == season.Id, cancellationToken);
    }

    /// <summary>Whether the user may book, cancel and record practice of the team: its captain, or somebody who may manage it.</summary>
    public static async Task<bool> MayBookPractice(AppDbContext context, int clubId, int userId, int teamId, CancellationToken cancellationToken)
    {
        var isCaptain = await context.Teams
            .Where(t => t.Id == teamId && t.ClubId == clubId)
            .AnyAsync(t => context.ClubMembers.Any(m => m.Id == t.CaptainMemberId && m.UserId == userId && m.ClubId == clubId), cancellationToken);

        return isCaptain || await MayManage(context, clubId, userId, teamId, cancellationToken);
    }

    /// <summary>Loads a team of the club with its members and practice windows, or throws <see cref="EntityNotFoundException"/>.</summary>
    public static async Task<Team> LoadTeam(AppDbContext context, int clubId, int teamId, CancellationToken cancellationToken)
        => await context.Teams
               .Include(t => t.Members)
               .Include(t => t.PracticeWindows)
               .AsSplitQuery()
               .FirstOrDefaultAsync(t => t.Id == teamId && t.ClubId == clubId, cancellationToken)
           ?? throw new EntityNotFoundException(typeof(Team), teamId);
}

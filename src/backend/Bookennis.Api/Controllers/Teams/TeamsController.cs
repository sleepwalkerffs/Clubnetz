using Bookennis.Api.Business.Shared;
using Bookennis.Api.Business.Teams;
using Bookennis.Api.Infrastructure;
using Bookennis.Api.Infrastructure.Authorization;
using Bookennis.Api.Infrastructure.Authorization.Models;
using Bookennis.Api.Infrastructure.User;
using Bookennis.Domain.Teams;
using Bookennis.Global.Intervals;
using Bookennis.Shared.Controller.Teams;
using Fusonic.Extensions.Common.Security;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Bookennis.Api.Controllers.Teams;

/// <summary>
/// Teams of a season, their members and captains (managed with <c>TeamsManage</c>, youth teams also with <c>YouthTeamsManage</c>), and the team
/// practice the captain books. Signed-in users only, never with an API key.
/// </summary>
[Authorize(AuthorizationPolicies.TeamMember)]
public class TeamsController(IMediator mediator, IUserAccessor userAccessor, IAuthorizationService authorizationService) : ClubControllerBase
{
    // ---- Teams page (sports director, youth sports director, admin) ----

    [HttpGet]
    [Authorize(AuthorizationPolicies.TeamManager)]
    public Task<TeamsBoardDto> GetTeamsBoard(int clubId, [FromQuery] int seasonId, CancellationToken cancellationToken)
        => mediator.Send(new GetTeamsBoard(clubId, userAccessor.GetUserId(), seasonId), cancellationToken);

    [HttpPost]
    [Authorize(AuthorizationPolicies.TeamManager)]
    public Task<TeamDto> CreateTeam(int clubId, [FromBody] SaveTeamModel model, CancellationToken cancellationToken)
        => mediator.Send(new CreateTeam(clubId, userAccessor.GetUserId(), model.SeasonId, model.Name, (Domain.Courts.Sport)model.Sport, model.IsYouth), cancellationToken);

    [HttpPut("{teamId:int}")]
    public async Task<TeamDto> UpdateTeam(int clubId, int teamId, [FromBody] SaveTeamModel model, CancellationToken cancellationToken)
    {
        await EnsureManages(teamId);
        return await mediator.Send(new UpdateTeam(clubId, userAccessor.GetUserId(), teamId, model.Name, (Domain.Courts.Sport)model.Sport, model.IsYouth), cancellationToken);
    }

    /// <summary>Deletes the team. With upcoming practices it fails with <c>TeamHasUpcomingPractices</c> unless <c>cancelUpcomingPractices</c> confirms it.</summary>
    [HttpDelete("{teamId:int}")]
    public async Task<DeleteTeamResult> DeleteTeam(int clubId, int teamId, [FromQuery] bool cancelUpcomingPractices, CancellationToken cancellationToken)
    {
        await EnsureManages(teamId);
        return await mediator.Send(new DeleteTeam(clubId, userAccessor.GetUserId(), teamId, cancelUpcomingPractices), cancellationToken);
    }

    [HttpPost("{teamId:int}/members")]
    public async Task<TeamDto> AddTeamMembers(int clubId, int teamId, [FromBody] TeamMembersModel model, CancellationToken cancellationToken)
    {
        await EnsureManages(teamId);
        return await mediator.Send(new AddTeamMembers(clubId, userAccessor.GetUserId(), teamId, model.MemberIds), cancellationToken);
    }

    [HttpDelete("{teamId:int}/members/{memberId:int}")]
    public async Task<TeamDto> RemoveTeamMember(int clubId, int teamId, int memberId, CancellationToken cancellationToken)
    {
        await EnsureManages(teamId);
        return await mediator.Send(new RemoveTeamMember(clubId, userAccessor.GetUserId(), teamId, memberId), cancellationToken);
    }

    /// <summary>Moves a member to another team of the season. A captain loses the captaincy of the old team.</summary>
    [HttpPost("{teamId:int}/members/{memberId:int}/move")]
    public async Task<List<TeamDto>> MoveTeamMember(int clubId, int teamId, int memberId, [FromBody] MoveTeamMemberModel model, CancellationToken cancellationToken)
    {
        await EnsureManages(teamId);
        await EnsureManages(model.ToTeamId);
        return await mediator.Send(new MoveTeamMember(clubId, userAccessor.GetUserId(), teamId, model.ToTeamId, memberId), cancellationToken);
    }

    [HttpPut("{teamId:int}/captain")]
    public async Task<TeamDto> SetTeamCaptain(int clubId, int teamId, [FromBody] SetTeamCaptainModel model, CancellationToken cancellationToken)
    {
        await EnsureManages(teamId);
        return await mediator.Send(new SetTeamCaptain(clubId, userAccessor.GetUserId(), teamId, model.MemberId), cancellationToken);
    }

    [HttpPut("{teamId:int}/practice-windows")]
    public async Task<TeamDto> SetPracticeWindows(int clubId, int teamId, [FromBody] SetPracticeWindowsModel model, CancellationToken cancellationToken)
    {
        await EnsureManages(teamId);
        var windows = model.Windows.ConvertAll(w => new PracticeWindowData(w.From, w.To, w.MinutesPerWeek, w.PlayModeId, w.ExcludePrimeTime, w.CourtIds.ToArray()));
        return await mediator.Send(new SetTeamPracticeWindows(clubId, userAccessor.GetUserId(), teamId, windows), cancellationToken);
    }

    /// <summary>Copies the teams of a season into a season without teams ("copy last season's teams").</summary>
    [HttpPost("copy")]
    [Authorize(AuthorizationPolicies.TeamManager)]
    public Task<CopyTeamsResult> CopyTeams(int clubId, [FromBody] CopyTeamsModel model, CancellationToken cancellationToken)
        => mediator.Send(new CopyTeams(clubId, userAccessor.GetUserId(), model.SourceSeasonId, model.TargetSeasonId), cancellationToken);

    [HttpPut("order")]
    [Authorize(AuthorizationPolicies.TeamManager)]
    public Task ReorderTeams(int clubId, [FromBody] ReorderTeamsModel model, CancellationToken cancellationToken)
        => mediator.Send(new ReorderTeams(clubId, userAccessor.GetUserId(), model.TeamIds), cancellationToken);

    // ---- Members: my teams and practice ----

    /// <summary>The teams of the caller and of the children of their family in the active season.</summary>
    [HttpGet("mine")]
    public Task<List<MyTeamDto>> GetMyTeams(int clubId, CancellationToken cancellationToken)
        => mediator.Send(new GetMyTeams(clubId, userAccessor.GetUserId()), cancellationToken);

    /// <summary>One team with its practices, for its members and its managers.</summary>
    [HttpGet("{teamId:int}/practice")]
    public async Task<MyTeamDto> GetTeamPractice(int clubId, int teamId, CancellationToken cancellationToken)
        => (await mediator.Send(new GetMyTeams(clubId, userAccessor.GetUserId(), teamId), cancellationToken)).Single();

    /// <summary>Books practice once or weekly. With <c>dryRun</c> nothing is booked and the result lists the dates that fit and those that don't.</summary>
    [HttpPost("{teamId:int}/practices")]
    public async Task<BookTeamPracticeResult> BookTeamPractice(int clubId, int teamId, [FromBody] BookTeamPracticeModel model, CancellationToken cancellationToken)
    {
        await EnsureBooksPractice(teamId);
        return await mediator.Send(
            new BookTeamPractice(
                clubId,
                userAccessor.GetUserId(),
                teamId,
                model.CourtIds,
                new DateTimeOffsetInterval(model.From, model.To.ToOffset(model.From.Offset)),
                model.RepeatWeeklyUntil,
                model.PlayerIds,
                model.DryRun),
            cancellationToken);
    }

    [HttpDelete("{teamId:int}/practices/{bookingId:int}")]
    public async Task CancelTeamPractice(int clubId, int teamId, int bookingId, CancellationToken cancellationToken)
    {
        await EnsureBooksPractice(teamId);
        await mediator.Send(new CancelTeamPractice(clubId, userAccessor.GetUserId(), teamId, bookingId), cancellationToken);
    }

    /// <summary>The captain sets who takes part (also afterwards, to record who was there).</summary>
    [HttpPut("{teamId:int}/practices/{bookingId:int}/players")]
    public async Task SetTeamPracticePlayers(int clubId, int teamId, int bookingId, [FromBody] SetPracticePlayersModel model, CancellationToken cancellationToken)
    {
        await EnsureBooksPractice(teamId);
        await mediator.Send(new SetTeamPracticePlayers(clubId, userAccessor.GetUserId(), teamId, bookingId, model.MemberIds), cancellationToken);
    }

    /// <summary>"I'm in" for the caller or a child of their family.</summary>
    [HttpPost("{teamId:int}/practices/{bookingId:int}/players/{memberId:int}")]
    public Task JoinTeamPractice(int clubId, int teamId, int bookingId, int memberId, CancellationToken cancellationToken)
        => mediator.Send(new AnswerTeamPractice(clubId, userAccessor.GetUserId(), teamId, bookingId, memberId, true), cancellationToken);

    /// <summary>"I'm out" for the caller or a child of their family.</summary>
    [HttpDelete("{teamId:int}/practices/{bookingId:int}/players/{memberId:int}")]
    public Task LeaveTeamPractice(int clubId, int teamId, int bookingId, int memberId, CancellationToken cancellationToken)
        => mediator.Send(new AnswerTeamPractice(clubId, userAccessor.GetUserId(), teamId, bookingId, memberId, false), cancellationToken);

    private Task EnsureManages(int teamId)
        => authorizationService.AuthorizeAsync(User, new TeamAuthorizationModel(teamId), AuthorizationPolicies.ManagesTeam).EnsureSucceeded();

    private Task EnsureBooksPractice(int teamId)
        => authorizationService.AuthorizeAsync(User, new TeamAuthorizationModel(teamId), AuthorizationPolicies.BooksTeamPractice).EnsureSucceeded();
}

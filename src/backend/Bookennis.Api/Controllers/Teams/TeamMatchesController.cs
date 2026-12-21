using Bookennis.Api.Business.Teams;
using Bookennis.Api.Infrastructure;
using Bookennis.Api.Infrastructure.Authorization;
using Bookennis.Api.Infrastructure.User;
using Bookennis.Shared.Controller.Teams;
using Fusonic.Extensions.Common.Security;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Bookennis.Api.Controllers.Teams;

/// <summary>
/// The club's match overview ("what is on this week"): every member of the club sees the matches of all teams, home and away. Members who are not
/// active see them without names. Signed-in users only, never with an API key.
/// </summary>
[Authorize(AuthorizationPolicies.TeamMatchViewer)]
public class TeamMatchesController(IMediator mediator, IUserAccessor userAccessor, IAuthorizationService authorizationService) : ClubControllerBase
{
    /// <summary>The matches from <c>from</c> to <c>to</c> (local dates of the club, at most 31 days).</summary>
    [HttpGet]
    public async Task<List<TeamMatchDto>> GetClubTeamMatches(int clubId, [FromQuery] DateOnly from, [FromQuery] DateOnly to, CancellationToken cancellationToken)
        => await mediator.Send(new GetClubTeamMatches(clubId, userAccessor.GetUserId(), from, to, await authorizationService.IsActiveMember(User)), cancellationToken);

    /// <summary>One match, as the overview shows it (its detail view, also from a match court's booking).</summary>
    [HttpGet("{matchId:int}")]
    public async Task<ActionResult<TeamMatchDto>> GetClubTeamMatch(int clubId, int matchId, CancellationToken cancellationToken)
        => await mediator.Send(new GetClubTeamMatch(clubId, userAccessor.GetUserId(), matchId, await authorizationService.IsActiveMember(User)), cancellationToken) is { } match
            ? match
            : NotFound();
}

using Bookennis.Api.Business.Search;
using Bookennis.Api.Infrastructure.Authorization;
using Bookennis.Api.Infrastructure.User;
using Bookennis.Shared.Controller.Search;
using Fusonic.Extensions.Common.Security;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Bookennis.Api.Controllers.Search;

/// <summary>
/// The search of the menu. Every member of the club may search; <see cref="SearchClub"/> only looks into what the member may open. Signed-in users
/// only, never with an API key: the hits can contain names and the books of the club.
/// </summary>
[Authorize(AuthorizationPolicies.ClubSearcher)]
public class SearchController(IMediator mediator, IUserAccessor userAccessor) : ClubControllerBase
{
    [HttpGet]
    public Task<ClubSearchResult> Search(int clubId, [FromQuery] string? q, CancellationToken cancellationToken)
        => mediator.Send(new SearchClub(clubId, userAccessor.GetUserId(), q, User.IsAdministrator()), cancellationToken);
}

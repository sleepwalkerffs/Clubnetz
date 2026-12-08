using Bookennis.Api.Business.Clubs;
using Bookennis.Api.Business.Demo;
using Bookennis.Api.Infrastructure.Authorization;
using Bookennis.Api.Infrastructure.Configuration;
using Bookennis.Api.Infrastructure.User;
using Bookennis.Shared.Controller.ClubRegistration;
using Fusonic.Extensions.Common.Security;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace Bookennis.Api.Controllers.Clubs;

/// <summary>A signed-in user registers a new club (cookie only, never an API key: there is no club yet, and the route has no club).</summary>
[Authorize(AuthorizationPolicies.AccountOwner)]
public class ClubRegistrationController(IMediator mediator, IUserAccessor userAccessor) : ControllerBase
{
    /// <summary>Creates the club with its courts, the first season and a 30-day trial, and makes the caller its admin. Returns the id of the club.</summary>
    [DisabledInDemo]
    [HttpPost]
    [EnableRateLimiting(RateLimitingConfiguration.EmailPolicy)]
    public Task<int> RegisterClub(RegisterClubRequest request, CancellationToken cancellationToken)
        => mediator.Send(new RegisterClub(
            userAccessor.GetUserId(),
            request.Name,
            (Domain.Courts.Sport)request.MainSport,
            (Domain.User.Country)request.Country,
            request.TimeZoneId,
            request.Currency,
            request.OpeningHours,
            request.PrimeTimeHours,
            request.CourtCount,
            request.SeasonStart,
            request.SeasonEnd,
            request.MemberCount,
            string.IsNullOrWhiteSpace(request.CurrentSystem) ? null : request.CurrentSystem.Trim(),
            string.IsNullOrWhiteSpace(request.ContactPhone) ? null : request.ContactPhone.Trim()), cancellationToken);
}

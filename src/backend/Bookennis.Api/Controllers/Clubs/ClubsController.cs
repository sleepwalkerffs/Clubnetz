using Bookennis.Api.Business.Clubs;
using Bookennis.Api.Infrastructure.Authorization;
using Bookennis.Domain.Clubs;
using Bookennis.Shared.Controller.Club;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Bookennis.Api.Controllers.Clubs;

/// <summary>The club's details (rules, opening hours, main sport). Also for a locked club (no basis): the app loads them for every club page.</summary>
[Authorize(AuthorizationPolicies.Member)]
[Business.Billing.AllowWithoutBasis]
public class ClubsController(IMediator mediator) : ControllerBase
{
    [HttpGet("{clubId:int}")]
    [Authorize(AuthorizationPolicies.Member)]
    // Also for a deactivated club: the club layout loads it before it shows that the club is deactivated
    [Business.Admin.AllowWhenDeactivated]
    public Task<ClubInformationResult> GetClub(int clubId, CancellationToken cancellationToken) => mediator.Send(new GetClubInformation(clubId), cancellationToken);

    [HttpPost("{clubId:int}")]
    [Authorize(AuthorizationPolicies.ClubAdministrator)]
    public Task UpdateClubInformation(int clubId, ClubInformationModel model, CancellationToken cancellationToken)
        => mediator.Send(
            new UpdateClubInformation(
                clubId,
                model.OpeningHours,
                new PrimeTimeSettings(
                    model.PrimeTimeSettings.IsEnabled,
                    model.PrimeTimeSettings.PrimeTimeHours,
                    model.PrimeTimeSettings.ApplicableWeekdays,
                    model.PrimeTimeSettings.RestrictChildren,
                    model.PrimeTimeSettings.RestrictGuests,
                    model.PrimeTimeSettings.ChildAgeThreshold),
                model.BookingGracePeriodInMinutes,
                model.BookingsPerWeek,
                (Domain.Courts.Sport?)model.MainSport),
            cancellationToken);
}
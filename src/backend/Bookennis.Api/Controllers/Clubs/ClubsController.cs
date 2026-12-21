using Bookennis.Api.Business.Clubs;
using Bookennis.Api.Business.Demo;
using Bookennis.Api.Infrastructure.Authorization;
using Bookennis.Domain.Clubs;
using Bookennis.Shared.Controller.Club;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Bookennis.Api.Controllers.Clubs;

/// <summary>The club's details (rules, opening hours, main sport), also for a locked club (no basis): the app loads them for every club page. And its logo.</summary>
[Authorize(AuthorizationPolicies.Member)]
public class ClubsController(IMediator mediator) : ControllerBase
{
    [HttpGet("{clubId:int}")]
    [Authorize(AuthorizationPolicies.Member)]
    // Also for a deactivated club: the club layout loads it before it shows that the club is deactivated
    [Business.Admin.AllowWhenDeactivated]
    [Business.Billing.AllowWithoutBasis]
    public Task<ClubInformationResult> GetClub(int clubId, CancellationToken cancellationToken) => mediator.Send(new GetClubInformation(clubId), cancellationToken);

    [HttpPost("{clubId:int}")]
    [Business.Billing.AllowWithoutBasis]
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

    /// <summary>The club's own logo, shown instead of its initials (read with <c>api/Profile/ClubLogo/{clubId}</c>). Not in the demo, whose visitors share a club.</summary>
    [DisabledInDemo]
    [HttpPost("{clubId:int}/Logo")]
    [Authorize(AuthorizationPolicies.ClubAdministrator)]
    [Consumes("multipart/form-data")]
    public Task<UploadClubLogoResult> UploadLogo(int clubId, IFormFile file, CancellationToken cancellationToken) => mediator.Send(new UploadClubLogo(clubId, file), cancellationToken);

    [DisabledInDemo]
    [HttpDelete("{clubId:int}/Logo")]
    [Authorize(AuthorizationPolicies.ClubAdministrator)]
    public Task DeleteLogo(int clubId, CancellationToken cancellationToken) => mediator.Send(new DeleteClubLogo(clubId), cancellationToken);
}
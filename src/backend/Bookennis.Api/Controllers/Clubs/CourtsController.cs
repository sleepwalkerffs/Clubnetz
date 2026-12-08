using Bookennis.Api.Business.Clubs;
using Bookennis.Api.Infrastructure.Authorization;
using Bookennis.Shared.Controller.Club;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Bookennis.Api.Controllers.Clubs;

/// <summary>The courts. Also for a locked club (no basis): its admin sees and changes the courts it is going to pay for.</summary>
[Authorize(AuthorizationPolicies.Member)]
[Business.Billing.AllowWithoutBasis]
public class CourtsController(IMediator mediator) : ClubControllerBase
{
    [HttpGet]
    public Task<GetCourtsResult> GetCourts(CancellationToken cancellationToken) => mediator.Send(new GetCourts(), cancellationToken);

    [HttpPost]
    [Authorize(AuthorizationPolicies.ClubAdministrator)]
    public Task<int> AddCourt(AddCourtRequest request, CancellationToken cancellationToken)
        => mediator.Send(new AddCourt(request.Name, request.Alias, request.IsIndoor, (Domain.Courts.Sport?)request.Sport), cancellationToken);

    [HttpPatch("{courtId:int}/Update")]
    [Authorize(AuthorizationPolicies.ClubAdministrator)]
    public Task EditCourt(int courtId, UpdateCourtRequest updateCourt, CancellationToken cancellationToken)
        => mediator.Send(new UpdateCourt(courtId, updateCourt.Name, updateCourt.Alias, updateCourt.Interval, updateCourt.SortOrder, updateCourt.IsIndoor, (Domain.Courts.Sport?)updateCourt.Sport), cancellationToken);

    /// <summary>Only a court that was never booked; one with bookings is closed instead (412 <c>CourtHasBookings</c>).</summary>
    [HttpDelete("{courtId:int}")]
    [Authorize(AuthorizationPolicies.ClubAdministrator)]
    public Task DeleteCourt(int courtId, CancellationToken cancellationToken)
        => mediator.Send(new DeleteCourt(courtId), cancellationToken);
}
using Bookennis.Api.Business.ClubProfile;
using Bookennis.Api.Infrastructure.Authorization;
using Bookennis.Api.Infrastructure.User;
using Bookennis.Shared.Controller.ClubProfile;
using Fusonic.Extensions.Common.Security;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Bookennis.Api.Controllers.ClubProfile;

[Authorize(AuthorizationPolicies.Member)]
public class ClubProfileController(IMediator mediator, IUserAccessor userAccessor) : ClubControllerBase
{
    /// <summary>Also for a locked club (no basis): the app shows from it that the club is not active.</summary>
    [HttpGet]
    [Business.Billing.AllowWithoutBasis]
    [Business.Admin.AllowWhenDeactivated]
    public Task<GetClubProfileResult> GetClubProfile([FromRoute] int clubId, CancellationToken cancellationToken)
    {
        var supportClubId = HttpContext.User.IsAdministrator() ? clubId : (int?)null;
        return mediator.Send(new GetClubProfile(userAccessor.GetUserId(), supportClubId), cancellationToken);
    }

    [HttpGet("BookingOptions")]
    public Task<GetBookingOptionsResult> GetBookingOptions([FromRoute] int clubId, CancellationToken cancellationToken)
        => mediator.Send(new GetBookingOptions(userAccessor.GetUserId(), clubId), cancellationToken);

    /// <summary>The cards the member pinned on "My club" (all of them, in order). They come back with the club profile.</summary>
    [HttpPut("PinnedCards")]
    public Task UpdatePinnedCards([FromRoute] int clubId, UpdatePinnedCardsModel model, CancellationToken cancellationToken)
        => mediator.Send(new UpdatePinnedCards(clubId, userAccessor.GetUserId(), model.Cards.ConvertAll(c => (Domain.Members.MyClubCard)c)), cancellationToken);
}
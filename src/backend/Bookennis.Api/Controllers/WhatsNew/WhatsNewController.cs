using Bookennis.Api.Business.WhatsNew;
using Bookennis.Api.Infrastructure.Authorization;
using Bookennis.Api.Infrastructure.User;
using Bookennis.Shared.Controller.WhatsNew;
using Fusonic.Extensions.Common.Security;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Bookennis.Api.Controllers.WhatsNew;

/// <summary>"What's new": the published release notes for the signed-in user (cookie only, never an API key).</summary>
[Authorize(AuthorizationPolicies.ApplicationUser)]
public class WhatsNewController(IMediator mediator, IUserAccessor userAccessor) : ControllerBase
{
    [HttpGet]
    public Task<WhatsNewResult> Get(CancellationToken cancellationToken)
        => mediator.Send(new GetWhatsNewReleases(userAccessor.GetUserId()), cancellationToken);

    /// <summary>Everything published until <paramref name="until"/> (the newest release the app showed; without it: until now) counts as read.</summary>
    [HttpPost("Seen")]
    public Task MarkSeen([FromQuery] DateTimeOffset? until, CancellationToken cancellationToken)
        => mediator.Send(new MarkWhatsNewSeen(userAccessor.GetUserId(), until), cancellationToken);
}

using Bookennis.Api.Business.Admin;
using Bookennis.Api.Business.Billing;
using Bookennis.Api.Business.Demo;
using Bookennis.Api.Business.Support;
using Bookennis.Api.Infrastructure.Authorization;
using Bookennis.Api.Infrastructure.Configuration;
using Bookennis.Api.Infrastructure.User;
using Bookennis.Shared.Controller.Support;
using Fusonic.Extensions.Common.Security;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace Bookennis.Api.Controllers.Support;

/// <summary>
/// The staff roles of a club write to the support of the platform. Cookie only (a message goes out in the name of a person), and also
/// open to a club without the basis or a deactivated club: those need support the most.
/// </summary>
[Authorize(AuthorizationPolicies.ClubStaff)]
[AllowWithoutBasis]
[AllowWhenDeactivated]
public class SupportController(IMediator mediator, IUserAccessor userAccessor) : ClubControllerBase
{
    /// <summary>Stores the request and sends it to the support mailbox; a reply goes to the email address of the sender. Returns the number of the request.</summary>
    [DisabledInDemo]
    [HttpPost]
    [EnableRateLimiting(RateLimitingConfiguration.SupportPolicy)]
    public Task<int> ContactSupport(int clubId, ContactSupportRequest request, CancellationToken cancellationToken)
        => mediator.Send(new ContactSupport(userAccessor.GetUserId(), clubId, (Domain.Support.SupportRequestType)request.Type, request.Subject, request.Message,
            request.Page, request.Browser), cancellationToken);
}

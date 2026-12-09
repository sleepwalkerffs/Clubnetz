using Bookennis.Api.Business.Admin;
using Bookennis.Api.Infrastructure.Authorization;
using Bookennis.Api.Infrastructure.User;
using Bookennis.Shared.Controller.Admin.Support;
using Fusonic.Extensions.Common.Security;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Bookennis.Api.Controllers.Admin;

/// <summary>The support requests of all clubs, only for application administrators (signed in with a cookie, never with an API key).</summary>
[Authorize(AuthorizationPolicies.ApplicationAdministrator)]
[Route("api/Admin/[controller]")]
public class SupportRequestsController(IMediator mediator, IUserAccessor userAccessor) : ControllerBase
{
    [HttpGet]
    public Task<AdminSupportRequestList> GetSupportRequests([FromQuery] SupportRequestFilter filter, CancellationToken cancellationToken)
        => mediator.Send(new GetAdminSupportRequests(filter), cancellationToken);

    [HttpGet("{id:int}")]
    public Task<AdminSupportRequestDetail> GetSupportRequest(int id, CancellationToken cancellationToken)
        => mediator.Send(new GetAdminSupportRequest(id), cancellationToken);

    [HttpPost("{id:int}/Done")]
    public Task MarkDone(int id, CancellationToken cancellationToken)
        => mediator.Send(new SetAdminSupportRequestDone(id, userAccessor.GetUserId(), true), cancellationToken);

    [HttpPost("{id:int}/Reopen")]
    public Task Reopen(int id, CancellationToken cancellationToken)
        => mediator.Send(new SetAdminSupportRequestDone(id, userAccessor.GetUserId(), false), cancellationToken);
}

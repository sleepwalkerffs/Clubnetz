using Bookennis.Api.Business.WhatsNew;
using Bookennis.Api.Infrastructure.Authorization;
using Bookennis.Api.Infrastructure.User;
using Bookennis.Shared.Controller.WhatsNew;
using Fusonic.Extensions.Common.Security;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Bookennis.Api.Controllers.Admin;

/// <summary>
/// The release notes ("What's new") of the installation: drafts, publishing and announcing them. Only for application administrators
/// (signed in with a cookie, never with an API key).
/// </summary>
[Authorize(AuthorizationPolicies.ApplicationAdministrator)]
[Route("api/Admin/[controller]")]
public class ReleasesController(IMediator mediator, IUserAccessor userAccessor) : ControllerBase
{
    [HttpGet]
    public Task<AdminReleaseList> GetReleases(CancellationToken cancellationToken)
        => mediator.Send(new GetAdminProductReleases(), cancellationToken);

    [HttpPut("{id:int}/Entries/{entryId:int}")]
    public Task UpdateEntry(int id, int entryId, UpdateReleaseEntryModel model, CancellationToken cancellationToken)
        => mediator.Send(new UpdateProductReleaseEntry(id, entryId, model), cancellationToken);

    /// <summary>Publishes the release, or sends what was not sent yet for a published one.</summary>
    [HttpPost("{id:int}/Publish")]
    public Task Publish(int id, PublishReleaseModel model, CancellationToken cancellationToken)
        => mediator.Send(new PublishProductRelease(id, userAccessor.GetUserId(), model.SendEmail, model.Push), cancellationToken);

    [HttpPost("{id:int}/Unpublish")]
    public Task Unpublish(int id, CancellationToken cancellationToken)
        => mediator.Send(new UnpublishProductRelease(id), cancellationToken);

    /// <summary>The email as it would go out, to the administrator, in both languages.</summary>
    [HttpPost("{id:int}/TestEmail")]
    public Task SendTestEmail(int id, CancellationToken cancellationToken)
        => mediator.Send(new SendProductReleaseTestEmail(id, userAccessor.GetUserId()), cancellationToken);
}

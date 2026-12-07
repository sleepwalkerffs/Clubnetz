using Bookennis.Api.Business.Billing;
using Bookennis.Api.Business.Demo;
using Bookennis.Api.Infrastructure.Authorization;
using Bookennis.Shared.Controller.Billing;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Authorization;

namespace Bookennis.Api.Controllers.Billing;

/// <summary>
/// What the club pays the platform: its modules, the subscription, the invoices. Prices and purchases are money matters, so only a
/// signed-in Admin of the club gets here, never an API key.
/// </summary>
[Route("api/Clubs/{clubId:int}/Billing")]
[Authorize(AuthorizationPolicies.ClubBillingManager)]
public class ClubBillingController(IMediator mediator) : ClubControllerBase
{
    [HttpGet]
    public Task<ClubBillingDto> GetBilling(int clubId, CancellationToken cancellationToken)
        => mediator.Send(new GetClubBilling(clubId), cancellationToken);

    [HttpPost("preview")]
    public Task<BillingPreviewDto> Preview(int clubId, [FromBody] BillingPreviewModel model, CancellationToken cancellationToken)
        => mediator.Send(new PreviewClubBilling(clubId, model), cancellationToken);

    [DisabledInDemo]
    [HttpPost("subscription")]
    public Task<ClubBillingDto> StartSubscription(int clubId, [FromBody] StartSubscriptionModel model, CancellationToken cancellationToken)
        => mediator.Send(new StartClubSubscription(clubId, model), cancellationToken);

    [DisabledInDemo]
    [HttpPut("subscription/contact")]
    public Task<ClubBillingDto> UpdateContact(int clubId, [FromBody] BillingContactDto contact, CancellationToken cancellationToken)
        => mediator.Send(new UpdateBillingContact(clubId, contact), cancellationToken);

    [DisabledInDemo]
    [HttpPost("subscription/cancel")]
    public Task<ClubBillingDto> Cancel(int clubId, CancellationToken cancellationToken)
        => mediator.Send(new SetClubSubscriptionCancelled(clubId, Cancel: true), cancellationToken);

    [DisabledInDemo]
    [HttpPost("subscription/resume")]
    public Task<ClubBillingDto> Resume(int clubId, CancellationToken cancellationToken)
        => mediator.Send(new SetClubSubscriptionCancelled(clubId, Cancel: false), cancellationToken);

    [DisabledInDemo]
    [HttpPost("modules")]
    public Task<ClubBillingDto> AddModules(int clubId, [FromBody] AddModulesModel model, CancellationToken cancellationToken)
        => mediator.Send(new AddClubModules(clubId, model), cancellationToken);

    [DisabledInDemo]
    [HttpDelete("modules/{module:int}")]
    public Task<ClubBillingDto> RemoveModule(int clubId, int module, CancellationToken cancellationToken)
        => mediator.Send(new RemoveClubModule(clubId, (ClubModule)module), cancellationToken);

    [DisabledInDemo]
    [HttpPost("courts")]
    public Task<ClubBillingDto> AddCourts(int clubId, [FromBody] AddCourtsModel model, CancellationToken cancellationToken)
        => mediator.Send(new AddClubCourts(clubId, model.Courts), cancellationToken);
}

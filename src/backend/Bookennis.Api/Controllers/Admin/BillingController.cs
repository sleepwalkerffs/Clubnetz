using Bookennis.Api.Business.Billing;
using Bookennis.Api.Infrastructure.Authorization;
using Bookennis.Shared.Controller.Billing;
using Bookennis.Api.Infrastructure.User;
using Fusonic.Extensions.Common.Security;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Bookennis.Api.Controllers.Admin;

/// <summary>The platform prices and what each club has: price lists, free modules, subscriptions and invoices (platform admin only).</summary>
[Authorize(AuthorizationPolicies.ApplicationAdministrator)]
[Route("api/Admin/[controller]")]
public class BillingController(IMediator mediator, IUserAccessor userAccessor) : ControllerBase
{
    [HttpGet("price-lists")]
    public Task<List<PriceListDto>> GetPriceLists(CancellationToken cancellationToken)
        => mediator.Send(new GetBillingPriceLists(), cancellationToken);

    [HttpPost("price-lists")]
    public Task<PriceListDto> CreatePriceList([FromBody] SavePriceListModel model, CancellationToken cancellationToken)
        => mediator.Send(new CreateBillingPriceList(model), cancellationToken);

    [HttpPut("price-lists/{priceListId:int}")]
    public Task<PriceListDto> UpdatePriceList(int priceListId, [FromBody] SavePriceListModel model, CancellationToken cancellationToken)
        => mediator.Send(new UpdateBillingPriceList(priceListId, model), cancellationToken);

    [HttpDelete("price-lists/{priceListId:int}")]
    public Task DeletePriceList(int priceListId, CancellationToken cancellationToken)
        => mediator.Send(new DeleteBillingPriceList(priceListId), cancellationToken);

    [HttpGet("clubs/{clubId:int}")]
    public Task<ClubBillingDto> GetClub(int clubId, CancellationToken cancellationToken)
        => mediator.Send(new GetClubBilling(clubId, IncludeEndedGrants: true), cancellationToken);

    [HttpPost("clubs/{clubId:int}/grants")]
    public Task<ClubBillingDto> Grant(int clubId, [FromBody] GrantModulesModel model, CancellationToken cancellationToken)
        => mediator.Send(new GrantClubModules(clubId, model, userAccessor.GetUserId()), cancellationToken);

    [HttpPost("clubs/{clubId:int}/grants/{grantId:int}/end")]
    public Task<ClubBillingDto> EndGrant(int clubId, int grantId, CancellationToken cancellationToken)
        => mediator.Send(new EndClubModuleGrant(clubId, grantId), cancellationToken);

    [HttpPut("clubs/{clubId:int}/grants/{grantId:int}/end")]
    public Task<ClubBillingDto> ChangeGrantEnd(int clubId, int grantId, [FromBody] ChangeGrantEndModel model, CancellationToken cancellationToken)
        => mediator.Send(new ChangeClubModuleGrantEnd(clubId, grantId, model.ValidUntil), cancellationToken);

    [HttpPost("clubs/{clubId:int}/subscription")]
    public Task<ClubBillingDto> StartSubscription(int clubId, [FromBody] AdminStartSubscriptionModel model, CancellationToken cancellationToken)
        => mediator.Send(new AdminStartClubSubscription(clubId, model), cancellationToken);

    [HttpPut("clubs/{clubId:int}/subscription/terms")]
    public Task<ClubBillingDto> UpdateTerms(int clubId, [FromBody] UpdateSubscriptionTermsModel model, CancellationToken cancellationToken)
        => mediator.Send(new UpdateClubSubscriptionTerms(clubId, model), cancellationToken);

    [HttpPut("clubs/{clubId:int}/subscription/contact")]
    public Task<ClubBillingDto> UpdateContact(int clubId, [FromBody] BillingContactDto contact, CancellationToken cancellationToken)
        => mediator.Send(new UpdateBillingContact(clubId, contact, IncludeEndedGrants: true), cancellationToken);

    [HttpPost("clubs/{clubId:int}/subscription/cancel")]
    public Task<ClubBillingDto> Cancel(int clubId, CancellationToken cancellationToken)
        => mediator.Send(new SetClubSubscriptionCancelled(clubId, Cancel: true, IncludeEndedGrants: true), cancellationToken);

    [HttpPost("clubs/{clubId:int}/subscription/resume")]
    public Task<ClubBillingDto> Resume(int clubId, CancellationToken cancellationToken)
        => mediator.Send(new SetClubSubscriptionCancelled(clubId, Cancel: false, IncludeEndedGrants: true), cancellationToken);

    [HttpPost("clubs/{clubId:int}/invoices/{invoiceId:int}/mark-paid")]
    public Task<ClubBillingDto> MarkPaid(int clubId, int invoiceId, CancellationToken cancellationToken)
        => mediator.Send(new MarkClubBillingInvoicePaid(clubId, invoiceId), cancellationToken);

    [HttpPost("clubs/{clubId:int}/invoices/{invoiceId:int}/void")]
    public Task<ClubBillingDto> Void(int clubId, int invoiceId, CancellationToken cancellationToken)
        => mediator.Send(new VoidClubBillingInvoice(clubId, invoiceId), cancellationToken);

    [HttpPost("clubs/{clubId:int}/invoices/{invoiceId:int}/send")]
    public Task<ClubBillingDto> Send(int clubId, int invoiceId, CancellationToken cancellationToken)
        => mediator.Send(new ResendClubBillingInvoice(clubId, invoiceId), cancellationToken);
}

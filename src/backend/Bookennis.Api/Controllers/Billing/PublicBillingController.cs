using System.Text;
using Bookennis.Api.Business.Billing;
using Bookennis.Api.Business.Payments.Stripe;
using Bookennis.Shared.Controller.Billing;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Bookennis.Api.Controllers.Billing;

/// <summary>
/// The public side of the platform prices (price page and calculator, nothing about clubs) and the endpoint Stripe reports the
/// platform's own invoices to. The webhook takes no sign-in: a request is only accepted with a valid signature of Stripe.
/// </summary>
[AllowAnonymous]
[Route("api/Billing")]
public class PublicBillingController(IMediator mediator, ILogger<PublicBillingController> logger) : ControllerBase
{
    private const int MaxPayloadBytes = 512 * 1024;

    [HttpGet("catalog")]
    public Task<BillingCatalogDto> GetCatalog(CancellationToken cancellationToken)
        => mediator.Send(new GetBillingCatalog(), cancellationToken);

    [HttpPost("quote")]
    public Task<PriceQuoteResult> Quote([FromBody] PriceQuoteRequest request, CancellationToken cancellationToken)
        => mediator.Send(new GetPriceQuote(request), cancellationToken);

    [HttpPost("Webhook")]
    [RequestSizeLimit(MaxPayloadBytes)]
    [ApiExplorerSettings(IgnoreApi = true)]
    public async Task<IActionResult> Webhook(CancellationToken cancellationToken)
    {
        // The signature covers the body exactly as it was sent, so it is read as text and not bound to a model
        using var reader = new StreamReader(Request.Body, Encoding.UTF8);
        var payload = await reader.ReadToEndAsync(cancellationToken);

        try
        {
            await mediator.Send(new ReceiveBillingWebhook(payload, Request.Headers["Stripe-Signature"].ToString()), cancellationToken);
        }
        catch (StripeSignatureException e)
        {
            logger.LogWarning(e, "A request to the billing webhook was rejected.");
            return BadRequest();
        }

        return Ok();
    }
}

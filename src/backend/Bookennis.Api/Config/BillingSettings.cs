namespace Bookennis.Api.Config;

/// <summary>
/// How the platform invoices the clubs for their modules (Stripe Invoicing on the platform's own account, the secret key of
/// <see cref="StripeSettings"/>). Without <see cref="WebhookSecret"/> nothing is sent to Stripe: invoices wait as "pending" and the
/// operator invoices by hand. Environment variables <c>Billing__WebhookSecret</c>, <c>Billing__TaxRateId</c>.
/// </summary>
public class BillingSettings
{
    /// <summary>
    /// Signing secret of the webhook endpoint <c>api/Billing/Webhook</c> (<c>whsec_...</c>), an endpoint for events of the platform
    /// account itself (not of connected accounts). Secret.
    /// </summary>
    public string? WebhookSecret { get; set; }

    /// <summary>
    /// Optional Stripe tax rate (<c>txr_...</c>) on every invoice, e.g. 20 % Austrian VAT. The prices include VAT, so it must be an INCLUSIVE rate
    /// (an exclusive one is refused and the invoices stay pending). Not set = no tax line.
    /// </summary>
    public string? TaxRateId { get; set; }
}

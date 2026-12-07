using System.Globalization;
using Bookennis.Api.Business.Payments;
using Bookennis.Api.Business.Payments.Stripe;
using Bookennis.Api.Config;
using Stripe;

namespace Bookennis.Api.Business.Billing.Stripe;

/// <summary>
/// Everything the billing of the clubs asks Stripe: customers and invoices on the platform's own account (never on a connected account
/// of a club). Besides <see cref="StripeGateway"/> the only class that talks to Stripe; tests replace this interface.
/// </summary>
public interface IStripeBillingGateway
{
    /// <summary>The secret key and the billing webhook secret are set.</summary>
    bool IsConfigured { get; }

    /// <summary>
    /// Invoices may go to Stripe: the prices include VAT, so the tax rate of <c>Billing__TaxRateId</c> (if set) must be inclusive and active.
    /// An exclusive rate would add VAT on top of the gross prices: then nothing is sent (the invoices stay pending) and an error is logged.
    /// </summary>
    Task<bool> CanSendInvoices(CancellationToken cancellationToken);

    Task<string> CreateCustomer(StripeBillingCustomer customer, CancellationToken cancellationToken);
    Task UpdateCustomer(string customerId, StripeBillingCustomer customer, CancellationToken cancellationToken);

    /// <summary>
    /// Makes the invoice at Stripe, finalizes it and lets Stripe email it. Safe to call again for the same invoice (a retry continues
    /// where the last attempt stopped): <paramref name="stripeInvoiceId"/> is the draft of an earlier attempt, if any.
    /// <paramref name="onDraftCreated"/> is called with the id of a new draft before anything else is added, so it can be saved.
    /// </summary>
    Task<StripeBillingInvoice> SendInvoice(string customerId, StripeBillingInvoiceData data, string? stripeInvoiceId,
        Func<string, Task> onDraftCreated, CancellationToken cancellationToken);

    Task<StripeBillingInvoice?> GetInvoice(string invoiceId, CancellationToken cancellationToken);
    Task VoidInvoice(string invoiceId, CancellationToken cancellationToken);

    /// <summary>The money came outside Stripe (e.g. a bank transfer to the operator): Stripe stops reminding.</summary>
    Task MarkInvoicePaidOutOfBand(string invoiceId, CancellationToken cancellationToken);

    /// <summary>Verifies a request to the billing webhook. Throws <see cref="StripeSignatureException"/>.</summary>
    StripeEventInfo ParseWebhookEvent(string payload, string? signatureHeader);
}

public record StripeBillingCustomer(int ClubId, string Name, string Email, string Street, string ZipCode, string City, string CountryCode, bool German);

public record StripeBillingInvoiceLine(string Text, long AmountCents);

public record StripeBillingInvoiceData(int InvoiceId, int ClubId, string Description, IReadOnlyList<StripeBillingInvoiceLine> Lines, string Currency, int DaysUntilDue);

/// <summary>
/// <see cref="Status"/>: Stripe's status (draft, open, paid, void, uncollectible). <see cref="PaymentProcessing"/>: a payment of the invoice
/// is on its way (its payment intent is "processing", e.g. a SEPA debit, which takes days); only <see cref="IStripeBillingGateway.GetInvoice"/> knows it.
/// </summary>
public record StripeBillingInvoice(string Id, string? Number, string Status, string? HostedUrl, string? PdfUrl, bool PaymentProcessing = false)
{
    public Domain.Billing.BillingInvoiceStatus ToStatus() => Status switch
    {
        "open" => Domain.Billing.BillingInvoiceStatus.Open,
        "paid" => Domain.Billing.BillingInvoiceStatus.Paid,
        "void" => Domain.Billing.BillingInvoiceStatus.Void,
        "uncollectible" => Domain.Billing.BillingInvoiceStatus.Uncollectible,
        _ => Domain.Billing.BillingInvoiceStatus.Pending,
    };
}

public class StripeBillingGateway(AppSettings appSettings, ILogger<StripeBillingGateway> logger) : IStripeBillingGateway
{
    /// <summary>A refused tax rate is read again after this long (it may have been archived and replaced, or the setting fixed).</summary>
    private static readonly TimeSpan RefusedTaxRateRecheck = TimeSpan.FromMinutes(10);

    /// <summary>
    /// The tax rate that was checked: a usable one stays usable (its inclusive flag can't change at Stripe), a refused one is checked again
    /// after <see cref="RefusedTaxRateRecheck"/>.
    /// </summary>
    private (string RateId, bool Usable, DateTimeOffset CheckedAt)? checkedTaxRate;

    public const string InvoiceIdMetadataKey = "clubnetz_invoice_id";
    private const string LineMetadataKey = "clubnetz_line";

    /// <summary>
    /// Stage, review environments and local machines may share one Stripe test account and count their ids from the same start:
    /// the host of the installation keeps their idempotency keys apart.
    /// </summary>
    private string KeyPrefix => $"clubnetz-{appSettings.AppUri.Host}";

    private StripeClient? client;

    public bool IsConfigured => !string.IsNullOrWhiteSpace(appSettings.Stripe.SecretKey) && !string.IsNullOrWhiteSpace(appSettings.Billing.WebhookSecret);

    private StripeClient Client => client ??= IsConfigured ? new StripeClient(appSettings.Stripe.SecretKey) : throw new PaymentsNotConfiguredException();

    public async Task<bool> CanSendInvoices(CancellationToken cancellationToken)
    {
        var rateId = appSettings.Billing.TaxRateId;
        if (string.IsNullOrWhiteSpace(rateId))
            return true;
        if (checkedTaxRate is { } known && known.RateId == rateId && (known.Usable || DateTimeOffset.UtcNow - known.CheckedAt < RefusedTaxRateRecheck))
            return known.Usable;

        var rate = await new TaxRateService(Client).GetAsync(rateId, cancellationToken: cancellationToken);
        var usable = rate.Inclusive && rate.Active;
        if (!usable)
        {
            logger.LogError("The billing tax rate {TaxRateId} is {State}: the prices include VAT, so it must be an active inclusive rate. Invoices stay pending until it is replaced.",
                rateId, rate.Inclusive ? "inactive" : "exclusive");
        }

        checkedTaxRate = (rateId, usable, DateTimeOffset.UtcNow);
        return usable;
    }

    public async Task<string> CreateCustomer(StripeBillingCustomer customer, CancellationToken cancellationToken)
    {
        var options = new CustomerCreateOptions
        {
            Name = customer.Name,
            Email = customer.Email,
            Address = AddressOf(customer),
            PreferredLocales = [customer.German ? "de" : "en"],
            Metadata = new Dictionary<string, string> { [StripeGateway.ClubIdMetadataKey] = customer.ClubId.ToString(CultureInfo.InvariantCulture) },
        };
        // A customer made by an attempt whose save was rolled back is found again (idempotency keys only last 24 hours)
        var clubId = customer.ClubId.ToString(CultureInfo.InvariantCulture);
        var existing = await new CustomerService(Client).ListAsync(new CustomerListOptions { Email = customer.Email, Limit = 100 }, cancellationToken: cancellationToken);
        if (existing.Data.FirstOrDefault(c => c.Metadata.TryGetValue(StripeGateway.ClubIdMetadataKey, out var id) && id == clubId) is { } found)
            return found.Id;

        var created = await new CustomerService(Client).CreateAsync(options, new RequestOptions { IdempotencyKey = $"{KeyPrefix}-customer-{customer.ClubId}" }, cancellationToken);
        return created.Id;
    }

    public async Task UpdateCustomer(string customerId, StripeBillingCustomer customer, CancellationToken cancellationToken)
    {
        var options = new CustomerUpdateOptions
        {
            Name = customer.Name,
            Email = customer.Email,
            Address = AddressOf(customer),
            PreferredLocales = [customer.German ? "de" : "en"],
        };
        await new CustomerService(Client).UpdateAsync(customerId, options, cancellationToken: cancellationToken);
    }

    public async Task<StripeBillingInvoice> SendInvoice(string customerId, StripeBillingInvoiceData data, string? stripeInvoiceId,
        Func<string, Task> onDraftCreated, CancellationToken cancellationToken)
    {
        var key = $"{KeyPrefix}-invoice-{data.InvoiceId}";
        Invoice? invoice = stripeInvoiceId is null ? await FindInvoice(customerId, data.InvoiceId, cancellationToken) : null;
        if (invoice is not null)
        {
            await onDraftCreated(invoice.Id);
        }
        else if (stripeInvoiceId is null)
        {
            var options = new InvoiceCreateOptions
            {
                Customer = customerId,
                Currency = data.Currency,
                CollectionMethod = "send_invoice",
                DaysUntilDue = data.DaysUntilDue,
                Description = data.Description,
                AutoAdvance = false,
                PendingInvoiceItemsBehavior = "exclude",
                DefaultTaxRates = string.IsNullOrWhiteSpace(appSettings.Billing.TaxRateId) ? null : [appSettings.Billing.TaxRateId],
                Metadata = new Dictionary<string, string>
                {
                    [StripeGateway.ClubIdMetadataKey] = data.ClubId.ToString(CultureInfo.InvariantCulture),
                    [InvoiceIdMetadataKey] = data.InvoiceId.ToString(CultureInfo.InvariantCulture),
                },
            };
            invoice = await new InvoiceService(Client).CreateAsync(options, new RequestOptions { IdempotencyKey = key }, cancellationToken);
            await onDraftCreated(invoice.Id);
        }
        else
        {
            invoice = await new InvoiceService(Client).GetAsync(stripeInvoiceId, cancellationToken: cancellationToken);
        }

        if (invoice.Status == "draft")
        {
            // A retry adds only the lines an attempt before did not add (each line carries its number)
            var items = await new InvoiceItemService(Client).ListAsync(new InvoiceItemListOptions { Invoice = invoice.Id, Limit = 100 }, cancellationToken: cancellationToken);
            var added = items.Data.Select(item => item.Metadata.TryGetValue(LineMetadataKey, out var number) ? number : null).ToHashSet();
            for (var i = 0; i < data.Lines.Count; i++)
            {
                var number = i.ToString(CultureInfo.InvariantCulture);
                if (added.Contains(number))
                    continue;

                var line = data.Lines[i];
                await new InvoiceItemService(Client).CreateAsync(new InvoiceItemCreateOptions
                {
                    Customer = customerId,
                    Invoice = invoice.Id,
                    Currency = data.Currency,
                    Amount = line.AmountCents,
                    Description = line.Text,
                    Metadata = new Dictionary<string, string> { [LineMetadataKey] = number },
                }, new RequestOptions { IdempotencyKey = $"{key}-line-{i}" }, cancellationToken);
            }

            invoice = await new InvoiceService(Client).FinalizeInvoiceAsync(invoice.Id, new InvoiceFinalizeOptions { AutoAdvance = true },
                new RequestOptions { IdempotencyKey = $"{key}-finalize" }, cancellationToken);
            invoice = await new InvoiceService(Client).SendInvoiceAsync(invoice.Id, new InvoiceSendOptions(),
                new RequestOptions { IdempotencyKey = $"{key}-send" }, cancellationToken);
        }

        return ToInvoice(invoice);
    }

    /// <summary>
    /// The invoice an earlier attempt made at Stripe although its id was not saved (the transaction of the attempt was rolled back).
    /// Listing is consistent right away, unlike the search.
    /// </summary>
    private async Task<Invoice?> FindInvoice(string customerId, int invoiceId, CancellationToken cancellationToken)
    {
        var id = invoiceId.ToString(CultureInfo.InvariantCulture);
        var invoices = await new InvoiceService(Client).ListAsync(new InvoiceListOptions { Customer = customerId, Limit = 100 }, cancellationToken: cancellationToken);
        return invoices.Data.FirstOrDefault(i => i.Status != "void" && i.Metadata.TryGetValue(InvoiceIdMetadataKey, out var value) && value == id);
    }

    public async Task<StripeBillingInvoice?> GetInvoice(string invoiceId, CancellationToken cancellationToken)
    {
        try
        {
            // The payments with their payment intents: a SEPA debit in flight is "processing" while the invoice is still open
            var options = new InvoiceGetOptions { Expand = ["payments", "payments.data.payment.payment_intent"] };
            var invoice = await new InvoiceService(Client).GetAsync(invoiceId, options, cancellationToken: cancellationToken);
            var processing = invoice.Payments?.Data?.Any(p => p.Payment?.PaymentIntent?.Status == "processing") ?? false;
            return ToInvoice(invoice) with { PaymentProcessing = processing };
        }
        catch (StripeException e) when (e.HttpStatusCode == System.Net.HttpStatusCode.NotFound)
        {
            return null;
        }
    }

    public Task VoidInvoice(string invoiceId, CancellationToken cancellationToken)
        => new InvoiceService(Client).VoidInvoiceAsync(invoiceId, cancellationToken: cancellationToken);

    public Task MarkInvoicePaidOutOfBand(string invoiceId, CancellationToken cancellationToken)
        => new InvoiceService(Client).PayAsync(invoiceId, new InvoicePayOptions { PaidOutOfBand = true }, cancellationToken: cancellationToken);

    public StripeEventInfo ParseWebhookEvent(string payload, string? signatureHeader)
    {
        if (!IsConfigured)
            throw new PaymentsNotConfiguredException();
        if (string.IsNullOrWhiteSpace(signatureHeader))
            throw new StripeSignatureException("The Stripe-Signature header is missing.");

        Event stripeEvent;
        try
        {
            // Only the ids are used; the invoice is loaded again from Stripe
            stripeEvent = EventUtility.ConstructEvent(payload, signatureHeader, appSettings.Billing.WebhookSecret, throwOnApiVersionMismatch: false);
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            throw new StripeSignatureException("The webhook request could not be verified.", e);
        }

        var objectId = (stripeEvent.Data?.Object as IHasId)?.Id;
        if (string.IsNullOrEmpty(stripeEvent.Id) || string.IsNullOrEmpty(stripeEvent.Type) || string.IsNullOrEmpty(objectId))
            throw new StripeSignatureException("The webhook event is incomplete.");

        return new StripeEventInfo(stripeEvent.Id, stripeEvent.Type, stripeEvent.Account, objectId);
    }

    private static AddressOptions AddressOf(StripeBillingCustomer customer) => new()
    {
        Line1 = customer.Street,
        PostalCode = customer.ZipCode,
        City = customer.City,
        Country = customer.CountryCode,
    };

    private static StripeBillingInvoice ToInvoice(Invoice invoice) => new(invoice.Id, invoice.Number, invoice.Status, invoice.HostedInvoiceUrl, invoice.InvoicePdf);
}

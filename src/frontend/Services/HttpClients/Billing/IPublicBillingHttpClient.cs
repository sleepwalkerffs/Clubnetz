using Bookennis.Shared.Controller.Billing;

namespace Bookennis.Client.Services.HttpClients.Billing;

/// <summary>The prices of the platform for everybody (<c>api/Billing</c>, anonymous): the public price page.</summary>
public interface IPublicBillingHttpClient
{
    public Task<HttpResult<BillingCatalogDto>> GetCatalog(CancellationToken cancellationToken = default);
    public Task<HttpResult<PriceQuoteResult>> Quote(PriceQuoteRequest request, CancellationToken cancellationToken = default);
}

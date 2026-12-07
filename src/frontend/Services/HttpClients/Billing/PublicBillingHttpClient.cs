using System.Net.Http.Json;
using System.Text.Json;
using Bookennis.Shared.Controller.Billing;

namespace Bookennis.Client.Services.HttpClients.Billing;

public class PublicBillingHttpClient(HttpClient httpClient, JsonSerializerOptions jsonOptions) : IPublicBillingHttpClient
{
    public async Task<HttpResult<BillingCatalogDto>> GetCatalog(CancellationToken cancellationToken = default)
        => await (await httpClient.GetAsync("Billing/catalog", cancellationToken)).AsHttpResult<BillingCatalogDto>(jsonOptions, cancellationToken);

    public async Task<HttpResult<PriceQuoteResult>> Quote(PriceQuoteRequest request, CancellationToken cancellationToken = default)
        => await (await httpClient.PostAsJsonAsync("Billing/quote", request, jsonOptions, cancellationToken)).AsHttpResult<PriceQuoteResult>(jsonOptions, cancellationToken);
}

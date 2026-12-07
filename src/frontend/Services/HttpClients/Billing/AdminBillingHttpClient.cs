using System.Net.Http.Json;
using System.Text.Json;
using Bookennis.Shared.Controller.Billing;

namespace Bookennis.Client.Services.HttpClients.Billing;

public class AdminBillingHttpClient(HttpClient httpClient, JsonSerializerOptions jsonOptions) : IAdminBillingHttpClient
{
    public async Task<HttpResult<List<PriceListDto>>> GetPriceLists(CancellationToken cancellationToken = default)
        => await (await httpClient.GetAsync("price-lists", cancellationToken)).AsHttpResult<List<PriceListDto>>(jsonOptions, cancellationToken);

    public async Task<HttpResult<PriceListDto>> CreatePriceList(SavePriceListModel model, CancellationToken cancellationToken = default)
        => await (await httpClient.PostAsJsonAsync("price-lists", model, jsonOptions, cancellationToken)).AsHttpResult<PriceListDto>(jsonOptions, cancellationToken);

    public async Task<HttpResult<PriceListDto>> UpdatePriceList(int priceListId, SavePriceListModel model, CancellationToken cancellationToken = default)
        => await (await httpClient.PutAsJsonAsync($"price-lists/{priceListId}", model, jsonOptions, cancellationToken)).AsHttpResult<PriceListDto>(jsonOptions, cancellationToken);

    public async Task<HttpResult> DeletePriceList(int priceListId, CancellationToken cancellationToken = default)
        => await (await httpClient.DeleteAsync($"price-lists/{priceListId}", cancellationToken)).AsHttpResult(jsonOptions, cancellationToken);

    public async Task<HttpResult<ClubBillingDto>> GetClubBilling(int clubId, CancellationToken cancellationToken = default)
        => await (await httpClient.GetAsync($"clubs/{clubId}", cancellationToken)).AsHttpResult<ClubBillingDto>(jsonOptions, cancellationToken);

    public async Task<HttpResult<ClubBillingDto>> GrantModules(int clubId, GrantModulesModel model, CancellationToken cancellationToken = default)
        => await (await httpClient.PostAsJsonAsync($"clubs/{clubId}/grants", model, jsonOptions, cancellationToken)).AsHttpResult<ClubBillingDto>(jsonOptions, cancellationToken);

    public async Task<HttpResult<ClubBillingDto>> EndGrant(int clubId, int grantId, CancellationToken cancellationToken = default)
        => await Post($"clubs/{clubId}/grants/{grantId}/end", cancellationToken);

    public async Task<HttpResult<ClubBillingDto>> ChangeGrantEnd(int clubId, int grantId, ChangeGrantEndModel model, CancellationToken cancellationToken = default)
        => await (await httpClient.PutAsJsonAsync($"clubs/{clubId}/grants/{grantId}/end", model, jsonOptions, cancellationToken)).AsHttpResult<ClubBillingDto>(jsonOptions, cancellationToken);

    public async Task<HttpResult<ClubBillingDto>> StartSubscription(int clubId, AdminStartSubscriptionModel model, CancellationToken cancellationToken = default)
        => await (await httpClient.PostAsJsonAsync($"clubs/{clubId}/subscription", model, jsonOptions, cancellationToken)).AsHttpResult<ClubBillingDto>(jsonOptions, cancellationToken);

    public async Task<HttpResult<ClubBillingDto>> UpdateTerms(int clubId, UpdateSubscriptionTermsModel model, CancellationToken cancellationToken = default)
        => await (await httpClient.PutAsJsonAsync($"clubs/{clubId}/subscription/terms", model, jsonOptions, cancellationToken)).AsHttpResult<ClubBillingDto>(jsonOptions, cancellationToken);

    public async Task<HttpResult<ClubBillingDto>> UpdateContact(int clubId, BillingContactDto contact, CancellationToken cancellationToken = default)
        => await (await httpClient.PutAsJsonAsync($"clubs/{clubId}/subscription/contact", contact, jsonOptions, cancellationToken)).AsHttpResult<ClubBillingDto>(jsonOptions, cancellationToken);

    public Task<HttpResult<ClubBillingDto>> CancelSubscription(int clubId, CancellationToken cancellationToken = default)
        => Post($"clubs/{clubId}/subscription/cancel", cancellationToken);

    public Task<HttpResult<ClubBillingDto>> ResumeSubscription(int clubId, CancellationToken cancellationToken = default)
        => Post($"clubs/{clubId}/subscription/resume", cancellationToken);

    public Task<HttpResult<ClubBillingDto>> MarkInvoicePaid(int clubId, int invoiceId, CancellationToken cancellationToken = default)
        => Post($"clubs/{clubId}/invoices/{invoiceId}/mark-paid", cancellationToken);

    public Task<HttpResult<ClubBillingDto>> VoidInvoice(int clubId, int invoiceId, CancellationToken cancellationToken = default)
        => Post($"clubs/{clubId}/invoices/{invoiceId}/void", cancellationToken);

    public Task<HttpResult<ClubBillingDto>> SendInvoice(int clubId, int invoiceId, CancellationToken cancellationToken = default)
        => Post($"clubs/{clubId}/invoices/{invoiceId}/send", cancellationToken);

    private async Task<HttpResult<ClubBillingDto>> Post(string url, CancellationToken cancellationToken)
        => await (await httpClient.PostAsync(url, null, cancellationToken)).AsHttpResult<ClubBillingDto>(jsonOptions, cancellationToken);
}

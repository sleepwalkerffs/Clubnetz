using System.Net.Http.Json;
using System.Text.Json;
using Bookennis.Shared.Controller.Billing;

namespace Bookennis.Client.Services.HttpClients.Billing;

public class BillingHttpClient(HttpClient httpClient, JsonSerializerOptions jsonOptions) : IBillingHttpClient
{
    public async Task<HttpResult<ClubBillingDto>> GetBilling(CancellationToken cancellationToken = default)
        => await (await httpClient.GetAsync("", cancellationToken)).AsHttpResult<ClubBillingDto>(jsonOptions, cancellationToken);

    public async Task<HttpResult<ClubBillingStatusDto>> GetStatus(CancellationToken cancellationToken = default)
        => await (await httpClient.GetAsync("status", cancellationToken)).AsHttpResult<ClubBillingStatusDto>(jsonOptions, cancellationToken);

    public async Task<HttpResult<BillingPreviewDto>> Preview(BillingPreviewModel model, CancellationToken cancellationToken = default)
        => await (await httpClient.PostAsJsonAsync("preview", model, jsonOptions, cancellationToken)).AsHttpResult<BillingPreviewDto>(jsonOptions, cancellationToken);

    public async Task<HttpResult<ClubBillingDto>> StartSubscription(StartSubscriptionModel model, CancellationToken cancellationToken = default)
        => await (await httpClient.PostAsJsonAsync("subscription", model, jsonOptions, cancellationToken)).AsHttpResult<ClubBillingDto>(jsonOptions, cancellationToken);

    public async Task<HttpResult<ClubBillingDto>> UpdateContact(BillingContactDto contact, CancellationToken cancellationToken = default)
        => await (await httpClient.PutAsJsonAsync("subscription/contact", contact, jsonOptions, cancellationToken)).AsHttpResult<ClubBillingDto>(jsonOptions, cancellationToken);

    public async Task<HttpResult<ClubBillingDto>> CancelSubscription(CancellationToken cancellationToken = default)
        => await (await httpClient.PostAsync("subscription/cancel", null, cancellationToken)).AsHttpResult<ClubBillingDto>(jsonOptions, cancellationToken);

    public async Task<HttpResult<ClubBillingDto>> ResumeSubscription(CancellationToken cancellationToken = default)
        => await (await httpClient.PostAsync("subscription/resume", null, cancellationToken)).AsHttpResult<ClubBillingDto>(jsonOptions, cancellationToken);

    public async Task<HttpResult<ClubBillingDto>> AddModules(AddModulesModel model, CancellationToken cancellationToken = default)
        => await (await httpClient.PostAsJsonAsync("modules", model, jsonOptions, cancellationToken)).AsHttpResult<ClubBillingDto>(jsonOptions, cancellationToken);

    public async Task<HttpResult<ClubBillingDto>> RemoveModule(ClubModule module, CancellationToken cancellationToken = default)
        => await (await httpClient.DeleteAsync($"modules/{(int)module}", cancellationToken)).AsHttpResult<ClubBillingDto>(jsonOptions, cancellationToken);

    public async Task<HttpResult<ClubBillingDto>> AddCourts(AddCourtsModel model, CancellationToken cancellationToken = default)
        => await (await httpClient.PostAsJsonAsync("courts", model, jsonOptions, cancellationToken)).AsHttpResult<ClubBillingDto>(jsonOptions, cancellationToken);
}

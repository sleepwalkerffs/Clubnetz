using Bookennis.Client.Services.HttpClients;
using Bookennis.Client.Services.HttpClients.Billing;
using Bookennis.Client.Services.Store.Base;
using Bookennis.Shared.Controller.Billing;

namespace Bookennis.Client.Services.Store.Billing;

public class BillingStore(IBillingHttpClient httpClient, IPublicBillingHttpClient publicHttpClient) : SemaphoreStore, IBillingStore
{
    public event Action? OnBillingChanged;
    public event Action? OnCatalogChanged;
    public event Action? OnStatusChanged;

    public ClubBillingStatusDto? Status { get; private set; }

    public ClubBillingDto? Billing { get; private set; }
    public PriceListDto? Catalog { get; private set; }
    public bool IsCatalogLoaded { get; private set; }

    public Task LoadBilling() => RunInLoadingContextAsync(async cancellationToken =>
    {
        var response = await httpClient.GetBilling(cancellationToken);
        if (response is { Success: true, Dto: not null })
        {
            Billing = response.Dto;
            OnBillingChanged?.Invoke();
        }
    }, nameof(LoadBilling));

    public async Task RefreshBilling()
    {
        var response = await httpClient.GetBilling();
        if (response is { Success: true, Dto: not null })
        {
            Billing = response.Dto;
            OnBillingChanged?.Invoke();
        }
    }

    public Task LoadStatus() => RunInLoadingContextAsync(async cancellationToken =>
    {
        // The status of another club must not show while this one loads
        Status = null;
        var response = await httpClient.GetStatus(cancellationToken);
        if (response is { Success: true, Dto: not null })
        {
            Status = response.Dto;
            OnStatusChanged?.Invoke();
        }
    }, nameof(LoadStatus));

    public async Task<HttpResult<BillingPreviewDto>?> Preview(BillingPreviewModel model)
    {
        HttpResult<BillingPreviewDto>? result = null;
        // A context per kind: a newer preview of the same kind (the admin ticks the next module) cancels the one still running
        await RunInLoadingContextAsync(async cancellationToken => result = await httpClient.Preview(model, cancellationToken), $"{nameof(Preview)}{model.Kind}");
        return result;
    }

    public Task<HttpResult<ClubBillingDto>> StartSubscription(StartSubscriptionModel model)
        => Save(cancellationToken => httpClient.StartSubscription(model, cancellationToken), nameof(StartSubscription));

    public Task<HttpResult<ClubBillingDto>> UpdateContact(BillingContactDto contact)
        => Save(cancellationToken => httpClient.UpdateContact(contact, cancellationToken), nameof(UpdateContact));

    public Task<HttpResult<ClubBillingDto>> CancelSubscription()
        => Save(cancellationToken => httpClient.CancelSubscription(cancellationToken), nameof(CancelSubscription));

    public Task<HttpResult<ClubBillingDto>> ResumeSubscription()
        => Save(cancellationToken => httpClient.ResumeSubscription(cancellationToken), nameof(ResumeSubscription));

    public Task<HttpResult<ClubBillingDto>> AddModules(AddModulesModel model)
        => Save(cancellationToken => httpClient.AddModules(model, cancellationToken), nameof(AddModules));

    public Task<HttpResult<ClubBillingDto>> RemoveModule(ClubModule module)
        => Save(cancellationToken => httpClient.RemoveModule(module, cancellationToken), nameof(RemoveModule));

    public Task<HttpResult<ClubBillingDto>> AddCourts(AddCourtsModel model)
        => Save(cancellationToken => httpClient.AddCourts(model, cancellationToken), nameof(AddCourts));

    public Task LoadCatalog() => RunInLoadingContextAsync(async cancellationToken =>
    {
        var response = await publicHttpClient.GetCatalog(cancellationToken);
        if (response is { Success: true, Dto: not null })
        {
            Catalog = response.Dto.PriceList;
            IsCatalogLoaded = true;
            OnCatalogChanged?.Invoke();
        }
    }, nameof(LoadCatalog));

    public async Task<HttpResult<PriceQuoteResult>?> Quote(PriceQuoteRequest request)
    {
        HttpResult<PriceQuoteResult>? result = null;
        await RunInLoadingContextAsync(async cancellationToken => result = await publicHttpClient.Quote(request, cancellationToken), nameof(Quote));
        return result;
    }

    /// <summary>Every change answers with the whole billing of the club: it replaces what the page shows.</summary>
    private async Task<HttpResult<ClubBillingDto>> Save(Func<CancellationToken, Task<HttpResult<ClubBillingDto>>> action, string contextName)
    {
        var result = (HttpResult<ClubBillingDto>)await RunInSavingContextAsync(async cancellationToken => await action(cancellationToken), contextName);
        if (result is { Success: true, Dto: not null })
        {
            Billing = result.Dto;
            OnBillingChanged?.Invoke();
        }

        return result;
    }
}

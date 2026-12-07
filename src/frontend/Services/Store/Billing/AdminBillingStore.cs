using Bookennis.Client.Services.HttpClients;
using Bookennis.Client.Services.HttpClients.Billing;
using Bookennis.Client.Services.Store.Base;
using Bookennis.Shared.Controller.Billing;

namespace Bookennis.Client.Services.Store.Billing;

public class AdminBillingStore(IAdminBillingHttpClient httpClient) : SemaphoreStore, IAdminBillingStore
{
    public event Action? OnPriceListsChanged;
    public event Action? OnClubBillingChanged;

    public List<PriceListDto>? PriceLists { get; private set; }
    public ClubBillingDto? ClubBilling { get; private set; }
    public int? ClubId { get; private set; }

    public Task LoadPriceLists() => RunInLoadingContextAsync(async cancellationToken =>
    {
        var response = await httpClient.GetPriceLists(cancellationToken);
        if (response is { Success: true, Dto: not null })
        {
            PriceLists = response.Dto;
            OnPriceListsChanged?.Invoke();
        }
    }, nameof(LoadPriceLists));

    public async Task<HttpResult<PriceListDto>> CreatePriceList(SavePriceListModel model)
        => (HttpResult<PriceListDto>)await RunInSavingContextAsync(async cancellationToken => await httpClient.CreatePriceList(model, cancellationToken), nameof(CreatePriceList));

    public async Task<HttpResult<PriceListDto>> UpdatePriceList(int priceListId, SavePriceListModel model)
        => (HttpResult<PriceListDto>)await RunInSavingContextAsync(async cancellationToken => await httpClient.UpdatePriceList(priceListId, model, cancellationToken), nameof(UpdatePriceList));

    public Task<HttpResult> DeletePriceList(int priceListId)
        => RunInSavingContextAsync(async cancellationToken => await httpClient.DeletePriceList(priceListId, cancellationToken), nameof(DeletePriceList));

    public Task LoadClubBilling(int clubId) => RunInLoadingContextAsync(async cancellationToken =>
    {
        if (ClubId != clubId)
        {
            // Never show the billing of the club that was open before
            ClubBilling = null;
            ClubId = clubId;
        }

        var response = await httpClient.GetClubBilling(clubId, cancellationToken);
        if (response is { Success: true, Dto: not null })
        {
            ClubBilling = response.Dto;
            OnClubBillingChanged?.Invoke();
        }
    }, nameof(LoadClubBilling));

    public Task<HttpResult<ClubBillingDto>> GrantModules(int clubId, GrantModulesModel model)
        => Save(clubId, cancellationToken => httpClient.GrantModules(clubId, model, cancellationToken), nameof(GrantModules));

    public Task<HttpResult<ClubBillingDto>> EndGrant(int clubId, int grantId)
        => Save(clubId, cancellationToken => httpClient.EndGrant(clubId, grantId, cancellationToken), nameof(EndGrant));

    public Task<HttpResult<ClubBillingDto>> ChangeGrantEnd(int clubId, int grantId, DateOnly? validUntil)
        => Save(clubId, cancellationToken => httpClient.ChangeGrantEnd(clubId, grantId, new ChangeGrantEndModel { ValidUntil = validUntil }, cancellationToken), nameof(ChangeGrantEnd));

    public Task<HttpResult<ClubBillingDto>> StartSubscription(int clubId, AdminStartSubscriptionModel model)
        => Save(clubId, cancellationToken => httpClient.StartSubscription(clubId, model, cancellationToken), nameof(StartSubscription));

    public Task<HttpResult<ClubBillingDto>> UpdateTerms(int clubId, UpdateSubscriptionTermsModel model)
        => Save(clubId, cancellationToken => httpClient.UpdateTerms(clubId, model, cancellationToken), nameof(UpdateTerms));

    public Task<HttpResult<ClubBillingDto>> UpdateContact(int clubId, BillingContactDto contact)
        => Save(clubId, cancellationToken => httpClient.UpdateContact(clubId, contact, cancellationToken), nameof(UpdateContact));

    public Task<HttpResult<ClubBillingDto>> CancelSubscription(int clubId)
        => Save(clubId, cancellationToken => httpClient.CancelSubscription(clubId, cancellationToken), nameof(CancelSubscription));

    public Task<HttpResult<ClubBillingDto>> ResumeSubscription(int clubId)
        => Save(clubId, cancellationToken => httpClient.ResumeSubscription(clubId, cancellationToken), nameof(ResumeSubscription));

    public Task<HttpResult<ClubBillingDto>> MarkInvoicePaid(int clubId, int invoiceId)
        => Save(clubId, cancellationToken => httpClient.MarkInvoicePaid(clubId, invoiceId, cancellationToken), nameof(MarkInvoicePaid));

    public Task<HttpResult<ClubBillingDto>> VoidInvoice(int clubId, int invoiceId)
        => Save(clubId, cancellationToken => httpClient.VoidInvoice(clubId, invoiceId, cancellationToken), nameof(VoidInvoice));

    public Task<HttpResult<ClubBillingDto>> SendInvoice(int clubId, int invoiceId)
        => Save(clubId, cancellationToken => httpClient.SendInvoice(clubId, invoiceId, cancellationToken), nameof(SendInvoice));

    /// <summary>Every change answers with the whole billing of the club: it replaces what the page shows.</summary>
    private async Task<HttpResult<ClubBillingDto>> Save(int clubId, Func<CancellationToken, Task<HttpResult<ClubBillingDto>>> action, string contextName)
    {
        var result = (HttpResult<ClubBillingDto>)await RunInSavingContextAsync(async cancellationToken => await action(cancellationToken), contextName);
        if (result is { Success: true, Dto: not null } && ClubId == clubId)
        {
            ClubBilling = result.Dto;
            OnClubBillingChanged?.Invoke();
        }

        return result;
    }
}

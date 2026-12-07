using Bookennis.Shared.Controller.Billing;

namespace Bookennis.Client.Services.HttpClients.Billing;

/// <summary>Price lists and the billing of the clubs in the admin panel (<c>api/Admin/Billing</c>, application administrators).</summary>
public interface IAdminBillingHttpClient
{
    public Task<HttpResult<List<PriceListDto>>> GetPriceLists(CancellationToken cancellationToken = default);
    public Task<HttpResult<PriceListDto>> CreatePriceList(SavePriceListModel model, CancellationToken cancellationToken = default);
    public Task<HttpResult<PriceListDto>> UpdatePriceList(int priceListId, SavePriceListModel model, CancellationToken cancellationToken = default);
    public Task<HttpResult> DeletePriceList(int priceListId, CancellationToken cancellationToken = default);

    public Task<HttpResult<ClubBillingDto>> GetClubBilling(int clubId, CancellationToken cancellationToken = default);
    public Task<HttpResult<ClubBillingDto>> GrantModules(int clubId, GrantModulesModel model, CancellationToken cancellationToken = default);
    public Task<HttpResult<ClubBillingDto>> EndGrant(int clubId, int grantId, CancellationToken cancellationToken = default);
    public Task<HttpResult<ClubBillingDto>> ChangeGrantEnd(int clubId, int grantId, ChangeGrantEndModel model, CancellationToken cancellationToken = default);
    public Task<HttpResult<ClubBillingDto>> StartSubscription(int clubId, AdminStartSubscriptionModel model, CancellationToken cancellationToken = default);
    public Task<HttpResult<ClubBillingDto>> UpdateTerms(int clubId, UpdateSubscriptionTermsModel model, CancellationToken cancellationToken = default);
    public Task<HttpResult<ClubBillingDto>> UpdateContact(int clubId, BillingContactDto contact, CancellationToken cancellationToken = default);
    public Task<HttpResult<ClubBillingDto>> CancelSubscription(int clubId, CancellationToken cancellationToken = default);
    public Task<HttpResult<ClubBillingDto>> ResumeSubscription(int clubId, CancellationToken cancellationToken = default);
    public Task<HttpResult<ClubBillingDto>> MarkInvoicePaid(int clubId, int invoiceId, CancellationToken cancellationToken = default);
    public Task<HttpResult<ClubBillingDto>> VoidInvoice(int clubId, int invoiceId, CancellationToken cancellationToken = default);
    public Task<HttpResult<ClubBillingDto>> SendInvoice(int clubId, int invoiceId, CancellationToken cancellationToken = default);
}

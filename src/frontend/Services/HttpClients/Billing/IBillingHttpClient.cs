using Bookennis.Shared.Controller.Billing;

namespace Bookennis.Client.Services.HttpClients.Billing;

/// <summary>The billing of the current club (<c>api/Clubs/{clubId}/Billing</c>, signed-in club admins only).</summary>
public interface IBillingHttpClient
{
    public Task<HttpResult<ClubBillingDto>> GetBilling(CancellationToken cancellationToken = default);

    /// <summary>Basis and unpaid invoices for the banner of My Club (club admins).</summary>
    public Task<HttpResult<ClubBillingStatusDto>> GetStatus(CancellationToken cancellationToken = default);
    public Task<HttpResult<BillingPreviewDto>> Preview(BillingPreviewModel model, CancellationToken cancellationToken = default);
    public Task<HttpResult<ClubBillingDto>> StartSubscription(StartSubscriptionModel model, CancellationToken cancellationToken = default);
    public Task<HttpResult<ClubBillingDto>> UpdateContact(BillingContactDto contact, CancellationToken cancellationToken = default);
    public Task<HttpResult<ClubBillingDto>> CancelSubscription(CancellationToken cancellationToken = default);
    public Task<HttpResult<ClubBillingDto>> ResumeSubscription(CancellationToken cancellationToken = default);
    public Task<HttpResult<ClubBillingDto>> AddModules(AddModulesModel model, CancellationToken cancellationToken = default);
    public Task<HttpResult<ClubBillingDto>> RemoveModule(ClubModule module, CancellationToken cancellationToken = default);
    public Task<HttpResult<ClubBillingDto>> AddCourts(AddCourtsModel model, CancellationToken cancellationToken = default);
}

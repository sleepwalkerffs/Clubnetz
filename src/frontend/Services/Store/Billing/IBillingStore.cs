using Bookennis.Client.Services.HttpClients;
using Bookennis.Client.Services.Store.Base;
using Bookennis.Shared.Controller.Billing;

namespace Bookennis.Client.Services.Store.Billing;

/// <summary>
/// The plan and billing of the open club (club admins, also in support mode) and the public prices of the platform
/// (<see cref="LoadCatalog"/>, <see cref="Quote"/> work without a club and without signing in).
/// </summary>
public interface IBillingStore : ISemaphoreStore
{
    event Action? OnBillingChanged;

    /// <summary>The billing of the open club; <c>null</c> until it was loaded.</summary>
    ClubBillingDto? Billing { get; }

    Task LoadBilling();

    /// <summary>Reads the billing again without the loading state (the invoices card polls it while an invoice is on its way to Stripe).</summary>
    Task RefreshBilling();

    event Action? OnStatusChanged;

    /// <summary>Basis and unpaid invoices of the open club (the banner of My Club); <c>null</c> until loaded.</summary>
    ClubBillingStatusDto? Status { get; }

    Task LoadStatus();

    /// <summary>What a change would cost before the admin confirms it (nothing is saved); <c>null</c> when a newer preview replaced it.</summary>
    Task<HttpResult<BillingPreviewDto>?> Preview(BillingPreviewModel model);

    Task<HttpResult<ClubBillingDto>> StartSubscription(StartSubscriptionModel model);
    Task<HttpResult<ClubBillingDto>> UpdateContact(BillingContactDto contact);
    Task<HttpResult<ClubBillingDto>> CancelSubscription();
    Task<HttpResult<ClubBillingDto>> ResumeSubscription();
    Task<HttpResult<ClubBillingDto>> AddModules(AddModulesModel model);

    /// <summary>Takes a booked module off for next year: the club keeps it until the subscription's <c>PaidUntil</c>.</summary>
    Task<HttpResult<ClubBillingDto>> RemoveModule(ClubModule module);

    Task<HttpResult<ClubBillingDto>> AddCourts(AddCourtsModel model);

    event Action? OnCatalogChanged;

    /// <summary>The price list valid today (public); <c>null</c> until loaded or when there is none.</summary>
    PriceListDto? Catalog { get; }

    /// <summary>The catalog was loaded (it may have no price list).</summary>
    bool IsCatalogLoaded { get; }

    Task LoadCatalog();

    /// <summary>The price calculator: what a year costs for the courts, members and modules (public); <c>null</c> when a newer quote replaced it.</summary>
    Task<HttpResult<PriceQuoteResult>?> Quote(PriceQuoteRequest request);
}

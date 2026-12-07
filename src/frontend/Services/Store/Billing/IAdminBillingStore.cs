using Bookennis.Client.Services.HttpClients;
using Bookennis.Client.Services.Store.Base;
using Bookennis.Shared.Controller.Billing;

namespace Bookennis.Client.Services.Store.Billing;

/// <summary>The admin panel: versions of the price list and the modules, subscription and invoices of a club.</summary>
public interface IAdminBillingStore : ISemaphoreStore
{
    event Action? OnPriceListsChanged;

    /// <summary>All versions of the price list, <c>null</c> until loaded.</summary>
    List<PriceListDto>? PriceLists { get; }

    Task LoadPriceLists();
    Task<HttpResult<PriceListDto>> CreatePriceList(SavePriceListModel model);
    Task<HttpResult<PriceListDto>> UpdatePriceList(int priceListId, SavePriceListModel model);
    Task<HttpResult> DeletePriceList(int priceListId);

    event Action? OnClubBillingChanged;

    /// <summary>The billing of <see cref="ClubId"/> (grants include the ended ones), <c>null</c> until loaded.</summary>
    ClubBillingDto? ClubBilling { get; }

    /// <summary>The club <see cref="ClubBilling"/> belongs to.</summary>
    int? ClubId { get; }

    Task LoadClubBilling(int clubId);
    Task<HttpResult<ClubBillingDto>> GrantModules(int clubId, GrantModulesModel model);

    /// <summary>Ends a grant yesterday.</summary>
    Task<HttpResult<ClubBillingDto>> EndGrant(int clubId, int grantId);

    /// <summary>Moves the last day of a free grant (<c>null</c> = no end; the day before its start revokes it).</summary>
    Task<HttpResult<ClubBillingDto>> ChangeGrantEnd(int clubId, int grantId, DateOnly? validUntil);

    Task<HttpResult<ClubBillingDto>> StartSubscription(int clubId, AdminStartSubscriptionModel model);
    Task<HttpResult<ClubBillingDto>> UpdateTerms(int clubId, UpdateSubscriptionTermsModel model);
    Task<HttpResult<ClubBillingDto>> UpdateContact(int clubId, BillingContactDto contact);
    Task<HttpResult<ClubBillingDto>> CancelSubscription(int clubId);
    Task<HttpResult<ClubBillingDto>> ResumeSubscription(int clubId);
    Task<HttpResult<ClubBillingDto>> MarkInvoicePaid(int clubId, int invoiceId);
    Task<HttpResult<ClubBillingDto>> VoidInvoice(int clubId, int invoiceId);

    /// <summary>Sends the invoice to Stripe again.</summary>
    Task<HttpResult<ClubBillingDto>> SendInvoice(int clubId, int invoiceId);
}

using Bookennis.Client.Services.HttpClients;
using Bookennis.Shared.Controller.Accounting;

namespace Bookennis.Client.Services.Store.Accounting;

// Tax limits, receipts from members, budget, VAT, donations and the exports for the tax adviser
public partial interface IAccountingStore
{
    Task<HttpResult<AccountingOptionsDto>> SaveOptions(SaveAccountingOptionsModel model);

    /// <summary>The tax limits of the selected year.</summary>
    TaxLimitsDto? TaxLimits { get; }
    Task LoadTaxLimits();

    /// <summary><c>null</c>: back to the defaults of the country.</summary>
    Task<HttpResult> SaveTaxLimits(List<TaxLimitModel>? limits);
    Task<HttpResult> SetTaxLimitValue(string key, int year, int value);
    Task<HttpResult> DismissCanteenHint();

    /// <summary>The receipts of the members: the open ones, or all of them with <see cref="ShowsAllExpenseClaims"/>.</summary>
    List<ExpenseClaimDto> ExpenseClaims { get; }
    bool ShowsAllExpenseClaims { get; }
    Task LoadExpenseClaims(bool all);
    Task<HttpResult<ExpenseClaimDto>> DecideExpenseClaim(ExpenseClaimDto claim, string decision, string? note);
    Task<HttpResult<AccountingEntryDetailDto>> BookExpenseClaim(ExpenseClaimDto claim, SaveAccountingEntryModel model);

    Task<HttpResult<ReceiptSuggestionDto>> ReadReceipt(int receiptId);

    /// <summary>The budget of the selected year.</summary>
    BudgetDto? Budget { get; }
    Task LoadBudget();
    Task<HttpResult<BudgetDto>> SaveBudget(int fiscalYearId, SaveBudgetModel model);
    Task<HttpResult<FileDownload>> GetBudgetPdf(int fiscalYearId);

    Task<HttpResult<VatReportDto>> GetVatReport(DateOnly from, DateOnly to);

    /// <summary><paramref name="kind"/>: "datev", "journal" or "receipts".</summary>
    Task<HttpResult<FileDownload>> ExportFor(int fiscalYearId, string kind);

    Task<HttpResult<DonationsDto>> GetDonations(int year);
    Task<HttpResult<FileDownload>> ExportDonors(int year);
    Task<HttpResult<DonationSettingsDto>> GetDonationSettings();
    Task<HttpResult<DonationSettingsDto>> SaveDonationSettings(SaveDonationSettingsModel model);
    Task<HttpResult<DonationCertificateDto>> IssueDonationCertificate(IssueDonationCertificateModel model);
    Task<HttpResult<FileDownload>> GetDonationCertificatePdf(int certificateId);
    Task<HttpResult> CancelDonationCertificate(int certificateId);
}

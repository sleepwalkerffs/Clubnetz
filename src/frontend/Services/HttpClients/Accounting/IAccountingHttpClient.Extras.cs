using Bookennis.Shared.Controller.Accounting;

namespace Bookennis.Client.Services.HttpClients.Accounting;

// Tax limits, receipts from members, budget, VAT, donations and the exports for the tax adviser
public partial interface IAccountingHttpClient
{
    Task<HttpResult<AccountingOptionsDto>> SaveOptions(SaveAccountingOptionsModel model, CancellationToken cancellationToken = default);

    Task<HttpResult<TaxLimitsDto>> GetTaxLimits(int fiscalYearId, CancellationToken cancellationToken = default);
    Task<HttpResult> SaveTaxLimits(SaveTaxLimitsModel model, CancellationToken cancellationToken = default);
    Task<HttpResult> SetTaxLimitValue(SetTaxLimitValueModel model, CancellationToken cancellationToken = default);
    Task<HttpResult> DismissCanteenHint(CancellationToken cancellationToken = default);

    Task<HttpResult<List<ExpenseClaimDto>>> GetExpenseClaims(bool openOnly, CancellationToken cancellationToken = default);

    /// <summary><paramref name="decision"/>: "approve", "ask" or "reject".</summary>
    Task<HttpResult<ExpenseClaimDto>> DecideExpenseClaim(int expenseClaimId, string decision, string? note, DateTimeOffset submittedAt, CancellationToken cancellationToken = default);
    Task<HttpResult<AccountingEntryDetailDto>> BookExpenseClaim(int expenseClaimId, SaveAccountingEntryModel model, DateTimeOffset submittedAt, CancellationToken cancellationToken = default);

    Task<HttpResult<ReceiptSuggestionDto>> ReadReceipt(int receiptId, CancellationToken cancellationToken = default);

    Task<HttpResult<BudgetDto>> GetBudget(int fiscalYearId, CancellationToken cancellationToken = default);
    Task<HttpResult<BudgetDto>> SaveBudget(int fiscalYearId, SaveBudgetModel model, CancellationToken cancellationToken = default);
    Task<HttpResult<FileDownload>> GetBudgetPdf(int fiscalYearId, CancellationToken cancellationToken = default);

    Task<HttpResult<VatReportDto>> GetVatReport(DateOnly from, DateOnly to, CancellationToken cancellationToken = default);

    /// <summary><paramref name="kind"/>: "datev", "journal" or "receipts".</summary>
    Task<HttpResult<FileDownload>> ExportFor(int fiscalYearId, string kind, CancellationToken cancellationToken = default);

    Task<HttpResult<DonationsDto>> GetDonations(int year, CancellationToken cancellationToken = default);
    Task<HttpResult<FileDownload>> ExportDonors(int year, CancellationToken cancellationToken = default);
    Task<HttpResult<DonationSettingsDto>> GetDonationSettings(CancellationToken cancellationToken = default);
    Task<HttpResult<DonationSettingsDto>> SaveDonationSettings(SaveDonationSettingsModel model, CancellationToken cancellationToken = default);
    Task<HttpResult<DonationCertificateDto>> IssueDonationCertificate(IssueDonationCertificateModel model, CancellationToken cancellationToken = default);
    Task<HttpResult<FileDownload>> GetDonationCertificatePdf(int certificateId, CancellationToken cancellationToken = default);
    Task<HttpResult> CancelDonationCertificate(int certificateId, CancellationToken cancellationToken = default);
}

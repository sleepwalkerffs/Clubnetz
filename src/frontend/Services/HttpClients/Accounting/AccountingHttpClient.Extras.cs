using System.Globalization;
using System.Net.Http.Json;
using Bookennis.Shared.Controller.Accounting;

namespace Bookennis.Client.Services.HttpClients.Accounting;

public partial class AccountingHttpClient
{
    public async Task<HttpResult<AccountingOptionsDto>> SaveOptions(SaveAccountingOptionsModel model, CancellationToken cancellationToken = default)
        => await (await httpClient.PutAsJsonAsync("options", model, jsonOptions, cancellationToken)).AsHttpResult<AccountingOptionsDto>(jsonOptions, cancellationToken);

    public async Task<HttpResult<TaxLimitsDto>> GetTaxLimits(int fiscalYearId, CancellationToken cancellationToken = default)
        => await (await httpClient.GetAsync($"fiscal-years/{fiscalYearId}/tax-limits", cancellationToken)).AsHttpResult<TaxLimitsDto>(jsonOptions, cancellationToken);

    public async Task<HttpResult> SaveTaxLimits(SaveTaxLimitsModel model, CancellationToken cancellationToken = default)
        => await (await httpClient.PutAsJsonAsync("tax-limits", model, jsonOptions, cancellationToken)).AsHttpResult(jsonOptions, cancellationToken);

    public async Task<HttpResult> SetTaxLimitValue(SetTaxLimitValueModel model, CancellationToken cancellationToken = default)
        => await (await httpClient.PutAsJsonAsync("tax-limits/value", model, jsonOptions, cancellationToken)).AsHttpResult(jsonOptions, cancellationToken);

    public async Task<HttpResult> DismissCanteenHint(CancellationToken cancellationToken = default)
        => await (await httpClient.PostAsync("canteen-hint/dismiss", null, cancellationToken)).AsHttpResult(jsonOptions, cancellationToken);

    public async Task<HttpResult<List<ExpenseClaimDto>>> GetExpenseClaims(bool openOnly, CancellationToken cancellationToken = default)
        => await (await httpClient.GetAsync(openOnly ? "expense-claims?openOnly=true" : "expense-claims", cancellationToken)).AsHttpResult<List<ExpenseClaimDto>>(jsonOptions, cancellationToken);

    public async Task<HttpResult<ExpenseClaimDto>> DecideExpenseClaim(int expenseClaimId, string decision, string? note, DateTimeOffset submittedAt, CancellationToken cancellationToken = default)
        => await (await httpClient.PostAsJsonAsync($"expense-claims/{expenseClaimId}/{decision}", new DecideExpenseClaimModel { Note = note, SubmittedAt = submittedAt }, jsonOptions, cancellationToken)).AsHttpResult<ExpenseClaimDto>(jsonOptions, cancellationToken);

    public async Task<HttpResult<AccountingEntryDetailDto>> BookExpenseClaim(int expenseClaimId, SaveAccountingEntryModel model, DateTimeOffset submittedAt, CancellationToken cancellationToken = default)
        => await (await httpClient.PostAsJsonAsync($"expense-claims/{expenseClaimId}/book?submittedAt={Uri.EscapeDataString(submittedAt.ToString("O"))}", model, jsonOptions, cancellationToken)).AsHttpResult<AccountingEntryDetailDto>(jsonOptions, cancellationToken);

    public async Task<HttpResult<ReceiptSuggestionDto>> ReadReceipt(int receiptId, CancellationToken cancellationToken = default)
        => await (await httpClient.PostAsync($"receipts/{receiptId}/read", null, cancellationToken)).AsHttpResult<ReceiptSuggestionDto>(jsonOptions, cancellationToken);

    public async Task<HttpResult<BudgetDto>> GetBudget(int fiscalYearId, CancellationToken cancellationToken = default)
        => await (await httpClient.GetAsync($"fiscal-years/{fiscalYearId}/budget", cancellationToken)).AsHttpResult<BudgetDto>(jsonOptions, cancellationToken);

    public async Task<HttpResult<BudgetDto>> SaveBudget(int fiscalYearId, SaveBudgetModel model, CancellationToken cancellationToken = default)
        => await (await httpClient.PutAsJsonAsync($"fiscal-years/{fiscalYearId}/budget", model, jsonOptions, cancellationToken)).AsHttpResult<BudgetDto>(jsonOptions, cancellationToken);

    public async Task<HttpResult<FileDownload>> GetBudgetPdf(int fiscalYearId, CancellationToken cancellationToken = default)
        => await (await httpClient.GetAsync($"fiscal-years/{fiscalYearId}/budget/pdf", cancellationToken)).AsFileHttpResult(jsonOptions, cancellationToken);

    public async Task<HttpResult<VatReportDto>> GetVatReport(DateOnly from, DateOnly to, CancellationToken cancellationToken = default)
        => await (await httpClient.GetAsync(string.Create(CultureInfo.InvariantCulture, $"vat-report?from={from:yyyy-MM-dd}&to={to:yyyy-MM-dd}"), cancellationToken)).AsHttpResult<VatReportDto>(jsonOptions, cancellationToken);

    public async Task<HttpResult<FileDownload>> ExportFor(int fiscalYearId, string kind, CancellationToken cancellationToken = default)
        => await (await httpClient.GetAsync($"fiscal-years/{fiscalYearId}/export/{kind}", cancellationToken)).AsFileHttpResult(jsonOptions, cancellationToken);

    public async Task<HttpResult<DonationsDto>> GetDonations(int year, CancellationToken cancellationToken = default)
        => await (await httpClient.GetAsync($"donations?year={year}", cancellationToken)).AsHttpResult<DonationsDto>(jsonOptions, cancellationToken);

    public async Task<HttpResult<FileDownload>> ExportDonors(int year, CancellationToken cancellationToken = default)
        => await (await httpClient.GetAsync($"donations/donors?year={year}", cancellationToken)).AsFileHttpResult(jsonOptions, cancellationToken);

    public async Task<HttpResult<DonationSettingsDto>> GetDonationSettings(CancellationToken cancellationToken = default)
        => await (await httpClient.GetAsync("donation-settings", cancellationToken)).AsHttpResult<DonationSettingsDto>(jsonOptions, cancellationToken);

    public async Task<HttpResult<DonationSettingsDto>> SaveDonationSettings(SaveDonationSettingsModel model, CancellationToken cancellationToken = default)
        => await (await httpClient.PutAsJsonAsync("donation-settings", model, jsonOptions, cancellationToken)).AsHttpResult<DonationSettingsDto>(jsonOptions, cancellationToken);

    public async Task<HttpResult<DonationCertificateDto>> IssueDonationCertificate(IssueDonationCertificateModel model, CancellationToken cancellationToken = default)
        => await (await httpClient.PostAsJsonAsync("donation-certificates", model, jsonOptions, cancellationToken)).AsHttpResult<DonationCertificateDto>(jsonOptions, cancellationToken);

    public async Task<HttpResult<FileDownload>> GetDonationCertificatePdf(int certificateId, CancellationToken cancellationToken = default)
        => await (await httpClient.GetAsync($"donation-certificates/{certificateId}/pdf", cancellationToken)).AsFileHttpResult(jsonOptions, cancellationToken);

    public async Task<HttpResult> CancelDonationCertificate(int certificateId, CancellationToken cancellationToken = default)
        => await (await httpClient.PostAsync($"donation-certificates/{certificateId}/cancel", null, cancellationToken)).AsHttpResult(jsonOptions, cancellationToken);
}

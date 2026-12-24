using Bookennis.Client.Services.HttpClients;
using Bookennis.Shared.Controller.Accounting;

namespace Bookennis.Client.Services.Store.Accounting;

public partial class AccountingStore
{
    public async Task<HttpResult<AccountingOptionsDto>> SaveOptions(SaveAccountingOptionsModel model)
        => (HttpResult<AccountingOptionsDto>)await Save(async cancellationToken =>
        {
            var result = await httpClient.SaveOptions(model, cancellationToken);
            if (result.Success)
                await Load();

            return result;
        }, nameof(SaveOptions));

    // ---------- tax limits ----------

    public TaxLimitsDto? TaxLimits { get; private set; }

    public Task LoadTaxLimits() => RunInLoadingContextAsync(async cancellationToken =>
    {
        if (selectedYearId is not { } yearId)
            return;

        // A failed load shows nothing rather than what was there before (e.g. of another club)
        var response = await httpClient.GetTaxLimits(yearId, cancellationToken);
        TaxLimits = response is { Success: true, Dto: not null } ? response.Dto : null;
        OnAccountingChanged?.Invoke();
    }, nameof(LoadTaxLimits));

    public Task<HttpResult> SaveTaxLimits(List<TaxLimitModel>? limits)
        => Save(async cancellationToken =>
        {
            var result = await httpClient.SaveTaxLimits(new SaveTaxLimitsModel { Limits = limits }, cancellationToken);
            if (result.Success)
                await LoadTaxLimits();

            return result;
        }, nameof(SaveTaxLimits));

    public Task<HttpResult> SetTaxLimitValue(string key, int year, int value)
        => Save(async cancellationToken =>
        {
            var result = await httpClient.SetTaxLimitValue(new SetTaxLimitValueModel { Key = key, Year = year, Value = value }, cancellationToken);
            if (result.Success)
                await LoadTaxLimits();

            return result;
        }, nameof(SetTaxLimitValue));

    public Task<HttpResult> DismissCanteenHint()
        => Save(async cancellationToken =>
        {
            var result = await httpClient.DismissCanteenHint(cancellationToken);
            if (result.Success)
                await LoadTaxLimits();

            return result;
        }, nameof(DismissCanteenHint));

    // ---------- receipts from members ----------

    public List<ExpenseClaimDto> ExpenseClaims { get; private set; } = [];
    public bool ShowsAllExpenseClaims { get; private set; }

    public Task LoadExpenseClaims(bool all) => RunInLoadingContextAsync(async cancellationToken =>
    {
        ShowsAllExpenseClaims = all;
        var response = await httpClient.GetExpenseClaims(!all, cancellationToken);
        ExpenseClaims = response is { Success: true, Dto: not null } ? response.Dto : [];
        OnAccountingChanged?.Invoke();
    }, nameof(LoadExpenseClaims));

    /// <summary>Only who keeps the books may see them (the server refuses auditors).</summary>
    private Task ReloadExpenseClaims() => Basics?.CanManage == true ? LoadExpenseClaims(ShowsAllExpenseClaims) : Task.CompletedTask;

    public async Task<HttpResult<ExpenseClaimDto>> DecideExpenseClaim(ExpenseClaimDto claim, string decision, string? note)
        => (HttpResult<ExpenseClaimDto>)await Save(async cancellationToken =>
        {
            var result = await httpClient.DecideExpenseClaim(claim.Id, decision, note, claim.SubmittedAt, cancellationToken);
            // Also when it was refused: the member may have changed or withdrawn it, and the treasurer needs the new version
            await Task.WhenAll(ReloadExpenseClaims(), LoadSummary());

            return result;
        }, nameof(DecideExpenseClaim));

    public async Task<HttpResult<AccountingEntryDetailDto>> BookExpenseClaim(ExpenseClaimDto claim, SaveAccountingEntryModel model)
        => (HttpResult<AccountingEntryDetailDto>)await Save(async cancellationToken =>
        {
            var result = await httpClient.BookExpenseClaim(claim.Id, model, claim.SubmittedAt, cancellationToken);
            if (result.Success)
                await AfterEntryChanged();
            else
                await ReloadExpenseClaims();

            return result;
        }, nameof(BookExpenseClaim));

    // Not in the saving context: the dialog of the entry shows its own progress and stays usable
    public Task<HttpResult<ReceiptSuggestionDto>> ReadReceipt(int receiptId) => httpClient.ReadReceipt(receiptId);

    // ---------- budget ----------

    public BudgetDto? Budget { get; private set; }

    public Task LoadBudget() => RunInLoadingContextAsync(async cancellationToken =>
    {
        if (selectedYearId is not { } yearId)
            return;

        var response = await httpClient.GetBudget(yearId, cancellationToken);
        Budget = response is { Success: true, Dto: not null } ? response.Dto : null;
        OnAccountingChanged?.Invoke();
    }, nameof(LoadBudget));

    public async Task<HttpResult<BudgetDto>> SaveBudget(int fiscalYearId, SaveBudgetModel model)
        => (HttpResult<BudgetDto>)await Save(async cancellationToken =>
        {
            var result = await httpClient.SaveBudget(fiscalYearId, model, cancellationToken);
            if (result is { Success: true, Dto: not null })
                Budget = result.Dto;

            return result;
        }, nameof(SaveBudget));

    public async Task<HttpResult<FileDownload>> GetBudgetPdf(int fiscalYearId)
        => (HttpResult<FileDownload>)await Save(async cancellationToken => await httpClient.GetBudgetPdf(fiscalYearId, cancellationToken), nameof(GetBudgetPdf));

    // ---------- VAT and exports ----------

    public Task<HttpResult<VatReportDto>> GetVatReport(DateOnly from, DateOnly to) => httpClient.GetVatReport(from, to);

    public async Task<HttpResult<FileDownload>> ExportFor(int fiscalYearId, string kind)
        => (HttpResult<FileDownload>)await Save(async cancellationToken => await httpClient.ExportFor(fiscalYearId, kind, cancellationToken), nameof(ExportFor));

    // ---------- donations ----------

    public Task<HttpResult<DonationsDto>> GetDonations(int year) => httpClient.GetDonations(year);

    public async Task<HttpResult<FileDownload>> ExportDonors(int year)
        => (HttpResult<FileDownload>)await Save(async cancellationToken => await httpClient.ExportDonors(year, cancellationToken), nameof(ExportDonors));

    public Task<HttpResult<DonationSettingsDto>> GetDonationSettings() => httpClient.GetDonationSettings();

    public async Task<HttpResult<DonationSettingsDto>> SaveDonationSettings(SaveDonationSettingsModel model)
        => (HttpResult<DonationSettingsDto>)await Save(async cancellationToken => await httpClient.SaveDonationSettings(model, cancellationToken), nameof(SaveDonationSettings));

    public async Task<HttpResult<DonationCertificateDto>> IssueDonationCertificate(IssueDonationCertificateModel model)
        => (HttpResult<DonationCertificateDto>)await Save(async cancellationToken => await httpClient.IssueDonationCertificate(model, cancellationToken), nameof(IssueDonationCertificate));

    public async Task<HttpResult<FileDownload>> GetDonationCertificatePdf(int certificateId)
        => (HttpResult<FileDownload>)await Save(async cancellationToken => await httpClient.GetDonationCertificatePdf(certificateId, cancellationToken), nameof(GetDonationCertificatePdf));

    public Task<HttpResult> CancelDonationCertificate(int certificateId)
        => Save(cancellationToken => httpClient.CancelDonationCertificate(certificateId, cancellationToken), nameof(CancelDonationCertificate));
}

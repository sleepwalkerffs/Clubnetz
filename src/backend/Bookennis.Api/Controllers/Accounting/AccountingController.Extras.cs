using Bookennis.Api.Business.Accounting;
using Bookennis.Api.Infrastructure.Authorization;
using Bookennis.Api.Infrastructure.Configuration;
using Bookennis.Api.Infrastructure.User;
using Bookennis.Shared.Controller.Accounting;
using Fusonic.Extensions.Common.Security;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace Bookennis.Api.Controllers.Accounting;

/// <summary>Tax limits, receipts from members, the budget, VAT, donations and the exports for the tax adviser.</summary>
public partial class AccountingController
{
    // ---------- options ----------

    [HttpPut("options")]
    [Authorize(AuthorizationPolicies.AccountingManager)]
    public Task<AccountingOptionsDto> SaveAccountingOptions(int clubId, [FromBody] SaveAccountingOptionsModel model, CancellationToken cancellationToken)
        => mediator.Send(new SaveAccountingOptions(clubId, model), cancellationToken);

    // ---------- tax limits ----------

    [HttpGet("fiscal-years/{fiscalYearId:int}/tax-limits")]
    [Authorize(AuthorizationPolicies.AccountingReader)]
    public Task<TaxLimitsDto> GetTaxLimits(int clubId, int fiscalYearId, CancellationToken cancellationToken)
        => mediator.Send(new GetTaxLimits(clubId, fiscalYearId, DateTimeOffset.UtcNow), cancellationToken);

    /// <summary>Saves all limits, <c>null</c> goes back to the defaults of the country.</summary>
    [HttpPut("tax-limits")]
    [Authorize(AuthorizationPolicies.AccountingManager)]
    public Task SaveTaxLimits(int clubId, [FromBody] SaveTaxLimitsModel model, CancellationToken cancellationToken)
        => mediator.Send(new SaveTaxLimits(clubId, model), cancellationToken);

    /// <summary>Days or hours of a calendar year for a limit that counts them.</summary>
    [HttpPut("tax-limits/value")]
    [Authorize(AuthorizationPolicies.AccountingManager)]
    public Task SetTaxLimitValue(int clubId, [FromBody] SetTaxLimitValueModel model, CancellationToken cancellationToken)
        => mediator.Send(new SetTaxLimitValue(clubId, model), cancellationToken);

    [HttpPost("canteen-hint/dismiss")]
    [Authorize(AuthorizationPolicies.AccountingManager)]
    public Task DismissCanteenHint(int clubId, CancellationToken cancellationToken)
        => mediator.Send(new DismissCanteenHint(clubId), cancellationToken);

    // ---------- receipts from members (their own side: ExpenseClaimsController) ----------

    /// <summary>What members sent. For the treasurer only: it holds their IBANs.</summary>
    [HttpGet("expense-claims")]
    [Authorize(AuthorizationPolicies.AccountingManager)]
    public Task<List<ExpenseClaimDto>> GetExpenseClaims(int clubId, [FromQuery] bool openOnly, CancellationToken cancellationToken)
        => mediator.Send(new GetExpenseClaims(clubId, openOnly), cancellationToken);

    [HttpPost("expense-claims/{expenseClaimId:int}/approve")]
    [Authorize(AuthorizationPolicies.AccountingManager)]
    public Task<ExpenseClaimDto> ApproveExpenseClaim(int clubId, int expenseClaimId, [FromBody] DecideExpenseClaimModel model, CancellationToken cancellationToken)
        => Decide(clubId, expenseClaimId, ExpenseClaimDecision.Approve, model, cancellationToken);

    [HttpPost("expense-claims/{expenseClaimId:int}/ask")]
    [Authorize(AuthorizationPolicies.AccountingManager)]
    public Task<ExpenseClaimDto> AskAboutExpenseClaim(int clubId, int expenseClaimId, [FromBody] DecideExpenseClaimModel model, CancellationToken cancellationToken)
        => Decide(clubId, expenseClaimId, ExpenseClaimDecision.Ask, model, cancellationToken);

    [HttpPost("expense-claims/{expenseClaimId:int}/reject")]
    [Authorize(AuthorizationPolicies.AccountingManager)]
    public Task<ExpenseClaimDto> RejectExpenseClaim(int clubId, int expenseClaimId, [FromBody] DecideExpenseClaimModel model, CancellationToken cancellationToken)
        => Decide(clubId, expenseClaimId, ExpenseClaimDecision.Reject, model, cancellationToken);

    [HttpPost("expense-claims/{expenseClaimId:int}/book")]
    [Authorize(AuthorizationPolicies.AccountingManager)]
    public Task<AccountingEntryDetailDto> BookExpenseClaim(int clubId, int expenseClaimId, [FromQuery] DateTimeOffset? submittedAt, [FromBody] SaveAccountingEntryModel model, CancellationToken cancellationToken)
        => mediator.Send(new BookExpenseClaim(clubId, userAccessor.GetUserId(), expenseClaimId, model, submittedAt, DateTimeOffset.UtcNow), cancellationToken);

    private Task<ExpenseClaimDto> Decide(int clubId, int expenseClaimId, ExpenseClaimDecision decision, DecideExpenseClaimModel model, CancellationToken cancellationToken)
        => mediator.Send(new DecideExpenseClaim(clubId, userAccessor.GetUserId(), expenseClaimId, decision, model.Note, model.SubmittedAt, DateTimeOffset.UtcNow), cancellationToken);

    // ---------- reading receipts ----------

    /// <summary>What an AI model reads from a receipt, for the treasurer to check. Nothing is saved.</summary>
    [Business.Demo.DisabledInDemo]
    [HttpPost("receipts/{receiptId:int}/read")]
    [Authorize(AuthorizationPolicies.AccountingManager)]
    [EnableRateLimiting(RateLimitingConfiguration.ReceiptReadingPolicy)]
    public Task<ReceiptSuggestionDto> ReadAccountingReceipt(int clubId, int receiptId, CancellationToken cancellationToken)
        => mediator.Send(new ReadAccountingReceipt(clubId, receiptId, DateTimeOffset.UtcNow), cancellationToken);

    // ---------- budget ----------

    [HttpGet("fiscal-years/{fiscalYearId:int}/budget")]
    [Authorize(AuthorizationPolicies.AccountingReader)]
    public Task<BudgetDto> GetBudget(int clubId, int fiscalYearId, CancellationToken cancellationToken)
        => mediator.Send(new GetBudget(clubId, fiscalYearId), cancellationToken);

    [HttpPut("fiscal-years/{fiscalYearId:int}/budget")]
    [Authorize(AuthorizationPolicies.AccountingManager)]
    public Task<BudgetDto> SaveBudget(int clubId, int fiscalYearId, [FromBody] SaveBudgetModel model, CancellationToken cancellationToken)
        => mediator.Send(new SaveBudget(clubId, fiscalYearId, model), cancellationToken);

    [HttpGet("fiscal-years/{fiscalYearId:int}/budget/pdf")]
    [Authorize(AuthorizationPolicies.AccountingReader)]
    public async Task<IActionResult> GetBudgetPdf(int clubId, int fiscalYearId, CancellationToken cancellationToken)
    {
        var file = await mediator.Send(new GetBudgetPdf(clubId, fiscalYearId), cancellationToken);
        return File(file.Data, AnnualReportFile.ContentType, file.FileName);
    }

    // ---------- VAT ----------

    [HttpGet("vat-report")]
    [Authorize(AuthorizationPolicies.AccountingReader)]
    public Task<VatReportDto> GetVatReport(int clubId, [FromQuery] DateOnly from, [FromQuery] DateOnly to, CancellationToken cancellationToken)
        => mediator.Send(new GetVatReport(clubId, from, to), cancellationToken);

    // ---------- exports for the tax adviser ----------

    [HttpGet("fiscal-years/{fiscalYearId:int}/export/datev")]
    [Authorize(AuthorizationPolicies.AccountingReader)]
    public async Task<IActionResult> ExportDatev(int clubId, int fiscalYearId, CancellationToken cancellationToken)
        => Download(await mediator.Send(new ExportDatev(clubId, fiscalYearId, DateTimeOffset.UtcNow), cancellationToken));

    [HttpGet("fiscal-years/{fiscalYearId:int}/export/journal")]
    [Authorize(AuthorizationPolicies.AccountingReader)]
    public async Task<IActionResult> ExportJournalCsv(int clubId, int fiscalYearId, CancellationToken cancellationToken)
        => Download(await mediator.Send(new ExportJournalCsv(clubId, fiscalYearId), cancellationToken));

    /// <summary>All receipts of the year in a ZIP.</summary>
    [HttpGet("fiscal-years/{fiscalYearId:int}/export/receipts")]
    [Authorize(AuthorizationPolicies.AccountingReader)]
    [EnableRateLimiting(RateLimitingConfiguration.ReceiptExportPolicy)]
    public async Task<IActionResult> ExportReceipts(int clubId, int fiscalYearId, CancellationToken cancellationToken)
    {
        var file = await mediator.Send(new ExportReceipts(clubId, fiscalYearId), cancellationToken);
        return File(file.Stream, "application/zip", file.FileName);
    }

    // ---------- donations: for the treasurer only (addresses and birth dates of members) ----------

    [HttpGet("donations")]
    [Authorize(AuthorizationPolicies.AccountingManager)]
    public Task<DonationsDto> GetDonations(int clubId, [FromQuery] int year, CancellationToken cancellationToken)
        => mediator.Send(new GetDonations(clubId, ValidYear(year)), cancellationToken);

    [HttpGet("donations/donors")]
    [Authorize(AuthorizationPolicies.AccountingManager)]
    public async Task<IActionResult> ExportDonors(int clubId, [FromQuery] int year, CancellationToken cancellationToken)
        => Download(await mediator.Send(new ExportDonors(clubId, ValidYear(year)), cancellationToken));

    [HttpGet("donation-settings")]
    [Authorize(AuthorizationPolicies.AccountingManager)]
    public Task<DonationSettingsDto> GetDonationSettings(int clubId, CancellationToken cancellationToken)
        => mediator.Send(new GetDonationSettings(clubId), cancellationToken);

    [HttpPut("donation-settings")]
    [Authorize(AuthorizationPolicies.AccountingManager)]
    public Task<DonationSettingsDto> SaveDonationSettings(int clubId, [FromBody] SaveDonationSettingsModel model, CancellationToken cancellationToken)
        => mediator.Send(new SaveDonationSettings(clubId, model), cancellationToken);

    [HttpPost("donation-certificates")]
    [Authorize(AuthorizationPolicies.AccountingManager)]
    public Task<DonationCertificateDto> IssueDonationCertificate(int clubId, [FromBody] IssueDonationCertificateModel model, CancellationToken cancellationToken)
        => mediator.Send(new IssueDonationCertificate(clubId, userAccessor.GetUserId(), model, DateTimeOffset.UtcNow), cancellationToken);

    [HttpGet("donation-certificates/{certificateId:int}/pdf")]
    [Authorize(AuthorizationPolicies.AccountingManager)]
    public async Task<IActionResult> GetDonationCertificatePdf(int clubId, int certificateId, CancellationToken cancellationToken)
        => Download(await mediator.Send(new GetDonationCertificatePdf(clubId, certificateId), cancellationToken));

    [HttpPost("donation-certificates/{certificateId:int}/cancel")]
    [Authorize(AuthorizationPolicies.AccountingManager)]
    public Task CancelDonationCertificate(int clubId, int certificateId, CancellationToken cancellationToken)
        => mediator.Send(new CancelDonationCertificate(clubId, certificateId, DateTimeOffset.UtcNow), cancellationToken);

    private FileContentResult Download(AccountingFile file) => File(file.Data, file.ContentType, file.FileName);

    /// <summary>A year out of range would be no date.</summary>
    private static int ValidYear(int year) => Math.Clamp(year, 2000, 2100);
}

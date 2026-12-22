using Bookennis.Api.Data;
using Bookennis.Domain.Accounting;
using Bookennis.Shared.Controller.Accounting;
using Microsoft.EntityFrameworkCore;
using AccountingCategoryKind = Bookennis.Domain.Accounting.AccountingCategoryKind;
using AccountingEntryKind = Bookennis.Domain.Accounting.AccountingEntryKind;
using AccountingEntryStatus = Bookennis.Domain.Accounting.AccountingEntryStatus;

namespace Bookennis.Api.Business.Accounting;

/// <summary>What the club switched on: VAT, reading receipts, the numbers for the tax adviser's DATEV.</summary>
public record SaveAccountingOptions(int ClubId, SaveAccountingOptionsModel Model) : ICommand<AccountingOptionsDto>
{
    public class Handler(AppDbContext context, IReceiptReader receiptReader) : IRequestHandler<SaveAccountingOptions, AccountingOptionsDto>
    {
        public async Task<AccountingOptionsDto> Handle(SaveAccountingOptions request, CancellationToken cancellationToken)
        {
            var settings = await context.GetAccountingSettings(request.ClubId, cancellationToken);
            var model = request.Model;
            // A server that can't read receipts keeps the choice of the club as it was
            settings.SetOptions(model.ChargesVat, receiptReader.IsAvailable ? model.ReadsReceipts : settings.ReadsReceipts, model.DatevConsultantNumber, model.DatevClientNumber);
            await context.SaveChangesAsync(cancellationToken);
            return AccountingOptions.ToDto(settings, receiptReader);
        }
    }
}

internal static class AccountingOptions
{
    public static AccountingOptionsDto ToDto(AccountingSettings settings, IReceiptReader receiptReader) => new()
    {
        ChargesVat = settings.ChargesVat,
        ReadsReceipts = settings.ReadsReceipts && receiptReader.IsAvailable,
        CanReadReceipts = receiptReader.IsAvailable,
        DatevConsultantNumber = settings.DatevConsultantNumber,
        DatevClientNumber = settings.DatevClientNumber,
    };
}

/// <summary>
/// The VAT of a period, by the date the money moved (Ist-Besteuerung): what is in the income, what is in the expenses and the difference.
/// Only what is stated on the lines; reverse charge and purchases from other EU countries are not covered.
/// </summary>
public record GetVatReport(int ClubId, DateOnly From, DateOnly To) : IQuery<VatReportDto>
{
    public class Handler(AppDbContext context) : IRequestHandler<GetVatReport, VatReportDto>
    {
        public async Task<VatReportDto> Handle(GetVatReport request, CancellationToken cancellationToken)
        {
            var kinds = await context.CategoryKinds(request.ClubId, cancellationToken);
            var lines = await context.AccountingEntries.AsNoTracking()
                .Where(e => e.ClubId == request.ClubId && e.Status == AccountingEntryStatus.Active && e.Kind == AccountingEntryKind.Booking && e.Date >= request.From && e.Date <= request.To)
                .SelectMany(e => e.Lines.Select(l => new { EntryId = e.Id, l.CategoryId, l.VatRateBp, l.AmountCents }))
                .ToListAsync(cancellationToken);

            // The VAT is rounded once per entry and rate, like on an invoice: how its lines are split over categories changes nothing
            var rows = lines
                .GroupBy(l => (Kind: kinds[l.CategoryId], l.VatRateBp))
                .OrderBy(g => g.Key.Kind).ThenBy(g => g.Key.VatRateBp is null).ThenByDescending(g => g.Key.VatRateBp)
                .Select(g =>
                {
                    var gross = g.Sum(l => (long)l.AmountCents);
                    var vat = g.GroupBy(l => l.EntryId).Sum(e => Vat.Included(e.Sum(l => l.AmountCents), g.Key.VatRateBp));
                    return new VatReportRowDto
                    {
                        Kind = (global::Bookennis.Shared.Controller.Accounting.AccountingCategoryKind)g.Key.Kind,
                        RateBp = g.Key.VatRateBp,
                        GrossCents = gross,
                        VatCents = vat,
                        NetCents = gross - vat,
                    };
                })
                .ToList();

            var output = rows.Where(r => (AccountingCategoryKind)r.Kind == AccountingCategoryKind.Income).Sum(r => r.VatCents);
            var input = rows.Where(r => (AccountingCategoryKind)r.Kind == AccountingCategoryKind.Expense).Sum(r => r.VatCents);
            return new VatReportDto
            {
                From = request.From,
                To = request.To,
                Rows = rows,
                OutputVatCents = output,
                InputVatCents = input,
                PayableCents = output - input,
                LinesWithoutRate = lines.Count(l => l.VatRateBp is null),
            };
        }
    }
}

internal static class AccountingVat
{
    /// <summary>
    /// An entry the app books by itself (a suggestion, a bank line with a rule) gets the VAT rates of its categories when the club charges
    /// VAT. What the treasurer saves is taken as it is.
    /// </summary>
    public static async Task<SaveAccountingEntryModel> WithDefaultRates(AppDbContext context, int clubId, SaveAccountingEntryModel model, CancellationToken cancellationToken)
    {
        if (model.Lines.Count == 0 || !await context.AccountingSettings.AnyAsync(s => s.ClubId == clubId && s.ChargesVat, cancellationToken))
            return model;

        var ids = model.Lines.Select(l => l.CategoryId).Distinct().ToList();
        var rates = await context.AccountingCategories.Where(c => c.ClubId == clubId && ids.Contains(c.Id)).ToDictionaryAsync(c => c.Id, c => c.VatRateBp, cancellationToken);
        return model with { Lines = model.Lines.Select(l => l with { VatRateBp = l.VatRateBp ?? rates.GetValueOrDefault(l.CategoryId) }).ToList() };
    }
}

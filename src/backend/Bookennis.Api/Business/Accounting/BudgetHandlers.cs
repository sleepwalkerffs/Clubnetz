using Bookennis.Api.Data;
using Bookennis.Api.Infrastructure;
using Bookennis.Domain.Accounting;
using Bookennis.Domain.Exceptions;
using Bookennis.Shared.Controller.Accounting;
using Fusonic.Extensions.Common.Entities;
using Microsoft.EntityFrameworkCore;
using AccountingCategoryKind = Bookennis.Domain.Accounting.AccountingCategoryKind;
using AccountingEntryKind = Bookennis.Domain.Accounting.AccountingEntryKind;

namespace Bookennis.Api.Business.Accounting;

/// <summary>What the club planned for a fiscal year (Voranschlag) next to what happened and to the year before.</summary>
public record GetBudget(int ClubId, int FiscalYearId) : IQuery<BudgetDto>
{
    public class Handler(AppDbContext context) : IRequestHandler<GetBudget, BudgetDto>
    {
        public async Task<BudgetDto> Handle(GetBudget request, CancellationToken cancellationToken)
        {
            var year = await context.GetFiscalYear(request.ClubId, request.FiscalYearId, cancellationToken);
            var previous = await context.GetPreviousFiscalYear(year, cancellationToken);
            var plan = await context.BudgetLines.AsNoTracking().Where(b => b.ClubId == request.ClubId && b.FiscalYearId == year.Id).ToListAsync(cancellationToken);
            var categories = await context.AccountingCategories.AsNoTracking().Where(c => c.ClubId == request.ClubId).ToListAsync(cancellationToken);
            var costCenters = await context.CostCenters.AsNoTracking().Where(c => c.ClubId == request.ClubId).ToDictionaryAsync(c => c.Id, c => c.Name, cancellationToken);

            var lines = (await context.ActiveEntries(request.ClubId, year.Id, cancellationToken)).Where(e => e.Kind == AccountingEntryKind.Booking).SelectMany(e => e.Lines).ToList();
            var actual = lines.GroupBy(l => l.CategoryId).ToDictionary(g => g.Key, g => g.Sum(l => (long)l.AmountCents));
            var before = previous is null ? null : AccountingBalances.ByCategory(await context.ActiveEntries(request.ClubId, previous.Id, cancellationToken));

            var rows = categories.InChartOrder()
                .Where(c => actual.ContainsKey(c.Id) || before?.ContainsKey(c.Id) == true || plan.Any(b => b.CategoryId == c.Id))
                .Select(c =>
                {
                    var own = plan.Where(b => b.CategoryId == c.Id).ToList();
                    // The line without a cost center is the rest: what no other line of the category counts
                    var planned = own.Where(b => b.CostCenterId is not null).Select(b => b.CostCenterId).ToHashSet();
                    long Actual(BudgetLine line) => lines
                        .Where(l => l.CategoryId == c.Id && (line.CostCenterId is null ? !planned.Contains(l.CostCenterId) : l.CostCenterId == line.CostCenterId))
                        .Sum(l => (long)l.AmountCents);

                    return new BudgetCategoryDto
                    {
                        CategoryId = c.Id,
                        Kind = (global::Bookennis.Shared.Controller.Accounting.AccountingCategoryKind)c.Kind,
                        BudgetCents = own.Sum(b => (long)b.AmountCents),
                        ActualCents = actual.GetValueOrDefault(c.Id),
                        PreviousActualCents = before?.GetValueOrDefault(c.Id),
                        Lines = own.OrderBy(b => b.CostCenterId is null)
                            .ThenBy(b => b.CostCenterId is { } id ? costCenters.GetValueOrDefault(id) : "", StringComparer.CurrentCultureIgnoreCase)
                            .Select(b => new BudgetLineDto { CostCenterId = b.CostCenterId, BudgetCents = b.AmountCents, ActualCents = Actual(b) })
                            .ToList(),
                    };
                })
                .ToList();

            long Sum(AccountingCategoryKind kind, Func<BudgetCategoryDto, long> amount) => rows.Where(r => (AccountingCategoryKind)r.Kind == kind).Sum(amount);
            return new BudgetDto
            {
                FiscalYearId = year.Id,
                PreviousFiscalYearId = previous?.Id,
                HasBudget = plan.Count > 0,
                Categories = rows,
                BudgetIncomeCents = Sum(AccountingCategoryKind.Income, r => r.BudgetCents),
                BudgetExpenseCents = Sum(AccountingCategoryKind.Expense, r => r.BudgetCents),
                ActualIncomeCents = Sum(AccountingCategoryKind.Income, r => r.ActualCents),
                ActualExpenseCents = Sum(AccountingCategoryKind.Expense, r => r.ActualCents),
                PreviousIncomeCents = before is null ? null : Sum(AccountingCategoryKind.Income, r => r.PreviousActualCents ?? 0),
                PreviousExpenseCents = before is null ? null : Sum(AccountingCategoryKind.Expense, r => r.PreviousActualCents ?? 0),
            };
        }
    }
}

/// <summary>Replaces the budget of an open fiscal year. A category is in it once, or once per cost center.</summary>
public record SaveBudget(int ClubId, int FiscalYearId, SaveBudgetModel Model) : ICommand<BudgetDto>
{
    public class Handler(AppDbContext context, IMediator mediator) : IRequestHandler<SaveBudget, BudgetDto>
    {
        public async Task<BudgetDto> Handle(SaveBudget request, CancellationToken cancellationToken)
        {
            await context.LockAccounting(request.ClubId, cancellationToken);
            var year = await context.GetFiscalYear(request.ClubId, request.FiscalYearId, cancellationToken);
            year.EnsureOpen();

            var lines = (request.Model.Lines ?? []).Where(l => l is not null && l.AmountCents != 0).ToList();
            if (lines.Count > BudgetLine.MaxLines || lines.DistinctBy(l => (l.CategoryId, l.CostCenterId)).Count() != lines.Count)
                throw new PreconditionException(AccountingErrorCode.AccountingBudgetInvalid, "A category is in the budget twice.");

            var categoryIds = lines.Select(l => l.CategoryId).Distinct().ToList();
            if (await context.AccountingCategories.CountAsync(c => c.ClubId == request.ClubId && categoryIds.Contains(c.Id), cancellationToken) != categoryIds.Count)
                throw new EntityNotFoundException(typeof(AccountingCategory));
            var costCenterIds = lines.Where(l => l.CostCenterId is not null).Select(l => l.CostCenterId!.Value).Distinct().ToList();
            if (await context.CostCenters.CountAsync(c => c.ClubId == request.ClubId && costCenterIds.Contains(c.Id), cancellationToken) != costCenterIds.Count)
                throw new EntityNotFoundException(typeof(CostCenter));

            var added = lines.ConvertAll(l => new BudgetLine(year, l.CategoryId, l.CostCenterId, l.AmountCents));
            context.BudgetLines.RemoveRange(await context.BudgetLines.Where(b => b.ClubId == request.ClubId && b.FiscalYearId == year.Id).ToListAsync(cancellationToken));
            await context.SaveChangesAsync(cancellationToken);
            context.AddRange(added);
            await context.SaveChangesAsync(cancellationToken);
            return await mediator.Send(new GetBudget(request.ClubId, year.Id), cancellationToken);
        }
    }
}

/// <summary>The budget as a PDF for the general meeting, in the language of the request.</summary>
public record GetBudgetPdf(int ClubId, int FiscalYearId) : IQuery<AnnualReportFile>
{
    public class Handler(AppDbContext context, IUserLanguageAccessor languageAccessor, IMediator mediator) : IRequestHandler<GetBudgetPdf, AnnualReportFile>
    {
        public async Task<AnnualReportFile> Handle(GetBudgetPdf request, CancellationToken cancellationToken)
        {
            var year = await context.GetFiscalYear(request.ClubId, request.FiscalYearId, cancellationToken);
            var previous = await context.GetPreviousFiscalYear(year, cancellationToken);
            var pdf = new BudgetPdf(languageAccessor.GetCultureInfo(), await context.GetAccountingRegion(request.ClubId, cancellationToken));
            var data = new BudgetPdfData(
                await context.Clubs.Where(c => c.Id == request.ClubId).Select(c => c.Name).SingleAsync(cancellationToken),
                year.Label,
                previous?.Label,
                await mediator.Send(new GetBudget(request.ClubId, year.Id), cancellationToken),
                await context.AccountingCategories.AsNoTracking().Where(c => c.ClubId == request.ClubId).ToDictionaryAsync(c => c.Id, cancellationToken),
                await context.CostCenters.AsNoTracking().Where(c => c.ClubId == request.ClubId).ToDictionaryAsync(c => c.Id, c => c.Name, cancellationToken));
            return new AnnualReportFile(pdf.Render(data), pdf.FileName(year.Label));
        }
    }
}

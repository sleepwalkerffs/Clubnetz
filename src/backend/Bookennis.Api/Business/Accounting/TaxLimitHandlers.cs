using System.Globalization;
using Bookennis.Api.Data;
using Bookennis.Domain.Accounting;
using Bookennis.Domain.Exceptions;
using Bookennis.Domain.User;
using Bookennis.Shared.Controller.Accounting;
using Microsoft.EntityFrameworkCore;
using AccountingCategoryKind = Bookennis.Domain.Accounting.AccountingCategoryKind;
using AccountingEntryKind = Bookennis.Domain.Accounting.AccountingEntryKind;
using AccountingEntryStatus = Bookennis.Domain.Accounting.AccountingEntryStatus;
using TaxLimitKind = Bookennis.Domain.Accounting.TaxLimitKind;
using TaxLimitMeasure = Bookennis.Domain.Accounting.TaxLimitMeasure;
using TaxLimitPeriod = Bookennis.Domain.Accounting.TaxLimitPeriod;
using TaxSphere = Bookennis.Domain.Accounting.TaxSphere;

namespace Bookennis.Api.Business.Accounting;

/// <summary>
/// The tax limits of the club and where it stands in a fiscal year. A limit by calendar year (VAT, turnover) counts the calendar year of
/// today, or the one the fiscal year ends in once it is over; it takes the entries of every fiscal year in it.
/// </summary>
public record GetTaxLimits(int ClubId, int FiscalYearId, DateTimeOffset Now) : IQuery<TaxLimitsDto>
{
    public class Handler(AppDbContext context) : IRequestHandler<GetTaxLimits, TaxLimitsDto>
    {
        private readonly Dictionary<(DateOnly From, DateOnly To), Dictionary<int, long>> sums = [];

        public async Task<TaxLimitsDto> Handle(GetTaxLimits request, CancellationToken cancellationToken)
        {
            var settings = await context.GetAccountingSettings(request.ClubId, cancellationToken);
            var year = await context.GetFiscalYear(request.ClubId, request.FiscalYearId, cancellationToken);
            var region = await context.GetAccountingRegion(request.ClubId, cancellationToken);
            var categories = await context.AccountingCategories.AsNoTracking().Where(c => c.ClubId == request.ClubId).ToListAsync(cancellationToken);
            var limits = TaxLimits.Of(settings, region, categories);

            var today = region.Today(request.Now);
            var calendarYear = (today > year.EndDate ? year.EndDate : today < year.StartDate ? year.StartDate : today).Year;

            var result = new List<TaxLimitDto>();
            foreach (var limit in limits)
            {
                var isFiscal = limit.Period == TaxLimitPeriod.FiscalYear;
                var (from, to) = isFiscal ? (year.StartDate, year.EndDate) : (new DateOnly(calendarYear, 1, 1), new DateOnly(calendarYear, 12, 31));
                // A limit that is switched off is only shown in its settings
                var value = !limit.IsActive ? 0 : await Value(limit, from, to);
                long? previous = limit is { IsActive: true, ConsecutiveYears: 2 } ? await Value(limit, from.AddYears(-1), from.AddDays(-1)) : null;

                result.Add(new TaxLimitDto
                {
                    Key = limit.Key,
                    Kind = (global::Bookennis.Shared.Controller.Accounting.TaxLimitKind)limit.Kind,
                    Name = limit.Name,
                    Limit = limit.Limit,
                    WarnPercent = limit.WarnPercent,
                    Measure = (global::Bookennis.Shared.Controller.Accounting.TaxLimitMeasure)limit.Measure,
                    Period = (global::Bookennis.Shared.Controller.Accounting.TaxLimitPeriod)limit.Period,
                    IsActive = limit.IsActive,
                    Spheres = limit.Spheres.ConvertAll(s => (global::Bookennis.Shared.Controller.Accounting.TaxSphere)s),
                    CategoryIds = limit.CategoryIds,
                    ConsecutiveYears = limit.ConsecutiveYears,
                    Value = value,
                    PreviousValue = previous,
                    PeriodLabel = isFiscal ? year.Label : calendarYear.ToString(CultureInfo.InvariantCulture),
                    ValueYear = calendarYear,
                    State = (global::Bookennis.Shared.Controller.Accounting.TaxLimitState)TaxLimitMath.State(limit, value, previous ?? 0),
                });
            }

            return new TaxLimitsDto
            {
                IsCustomized = settings.TaxLimits is not null,
                Limits = result,
                CanteenHintCategoryIds = settings.CanteenHintDismissed || region.Country is not (Country.Austria or Country.Germany)
                    ? []
                    : categories.Where(c => !c.IsArchived && c.TaxSphere == TaxSphere.AuxiliaryOperation && TaxLimitDefaults.IsCanteen(c)).Select(c => c.Id).ToList(),
            };

            async Task<long> Value(TaxLimit limit, DateOnly from, DateOnly to)
            {
                if (limit.IsManual)
                    return settings.TaxLimitValue(limit.Key, from.Year);

                var amounts = await Sums(request.ClubId, from, to, cancellationToken);
                long Sum(AccountingCategoryKind kind) => categories.Where(c => c.Kind == kind && limit.Counts(c)).Sum(c => amounts.GetValueOrDefault(c.Id));
                return limit.Measure switch
                {
                    TaxLimitMeasure.Profit => Sum(AccountingCategoryKind.Income) - Sum(AccountingCategoryKind.Expense),
                    TaxLimitMeasure.IncomeOrExpense => Math.Max(Sum(AccountingCategoryKind.Income), Sum(AccountingCategoryKind.Expense)),
                    _ => Sum(AccountingCategoryKind.Income),
                };
            }
        }

        /// <summary>What was booked per category in a period: the same period serves several limits.</summary>
        private async Task<Dictionary<int, long>> Sums(int clubId, DateOnly from, DateOnly to, CancellationToken cancellationToken)
        {
            if (!sums.TryGetValue((from, to), out var amounts))
            {
                amounts = await context.AccountingEntries
                    .Where(e => e.ClubId == clubId && e.Status == AccountingEntryStatus.Active && e.Kind == AccountingEntryKind.Booking && e.Date >= from && e.Date <= to)
                    .SelectMany(e => e.Lines)
                    .GroupBy(l => l.CategoryId)
                    .Select(g => new { g.Key, Sum = g.Sum(l => (long)l.AmountCents) })
                    .ToDictionaryAsync(g => g.Key, g => g.Sum, cancellationToken);
                sums[(from, to)] = amounts;
            }
            return amounts;
        }
    }
}

/// <summary>Saves the whole list of limits, or goes back to the defaults of the country (<c>null</c>).</summary>
public record SaveTaxLimits(int ClubId, SaveTaxLimitsModel Model) : ICommand
{
    public class Handler(AppDbContext context) : IRequestHandler<SaveTaxLimits>
    {
        public async Task<Unit> Handle(SaveTaxLimits request, CancellationToken cancellationToken)
        {
            var settings = await context.GetAccountingSettings(request.ClubId, cancellationToken);
            var known = await context.AccountingCategories.Where(c => c.ClubId == request.ClubId).Select(c => c.Id).ToListAsync(cancellationToken);

            // Categories that were deleted since are left out, never those of another club
            if (request.Model.Limits is { } given && (given.Count > TaxLimit.MaxLimits || given.Any(l => l is null || l.CategoryIds?.Count > 500 || l.Spheres?.Count > 10)))
                throw new PreconditionException(AccountingErrorCode.AccountingTaxLimitInvalid, "Invalid tax limits.");
            var knownIds = known.ToHashSet();
            settings.SetTaxLimits(request.Model.Limits?.Select(l => new TaxLimit
            {
                Key = string.IsNullOrWhiteSpace(l.Key) ? Guid.NewGuid().ToString("N") : l.Key,
                Kind = (TaxLimitKind)l.Kind,
                Name = l.Name,
                Limit = l.Limit,
                WarnPercent = l.WarnPercent,
                Measure = (TaxLimitMeasure)l.Measure,
                Period = (TaxLimitPeriod)l.Period,
                IsActive = l.IsActive,
                Spheres = (l.Spheres ?? []).ConvertAll(s => (TaxSphere)s),
                CategoryIds = (l.CategoryIds ?? []).Where(knownIds.Contains).Distinct().ToList(),
                ConsecutiveYears = l.ConsecutiveYears,
            }).ToList());
            await context.SaveChangesAsync(cancellationToken);
            return default;
        }
    }
}

/// <summary>Days the canteen was open or hours of club parties in a calendar year: nobody but the treasurer knows them.</summary>
public record SetTaxLimitValue(int ClubId, SetTaxLimitValueModel Model) : ICommand
{
    public class Handler(AppDbContext context) : IRequestHandler<SetTaxLimitValue>
    {
        public async Task<Unit> Handle(SetTaxLimitValue request, CancellationToken cancellationToken)
        {
            // Two of them at once must not overwrite each other: they are in one column
            await context.LockAccounting(request.ClubId, cancellationToken);
            var settings = await context.GetAccountingSettings(request.ClubId, cancellationToken);
            var limits = TaxLimits.Of(settings, await context.GetAccountingRegion(request.ClubId, cancellationToken), []);
            if (!limits.Any(l => l.Key == request.Model.Key && l.IsManual))
                throw new PreconditionException(AccountingErrorCode.AccountingTaxLimitInvalid, [TaxLimit.MaxNameLength.ToString(CultureInfo.InvariantCulture)], "No limit counts days or hours under this key.");

            settings.SetTaxLimitValue(request.Model.Key, request.Model.Year, request.Model.Value);
            await context.SaveChangesAsync(cancellationToken);
            return default;
        }
    }
}

/// <summary>The treasurer checked the tax sphere of the canteen: the hint is gone.</summary>
public record DismissCanteenHint(int ClubId) : ICommand
{
    public class Handler(AppDbContext context) : IRequestHandler<DismissCanteenHint>
    {
        public async Task<Unit> Handle(DismissCanteenHint request, CancellationToken cancellationToken)
        {
            (await context.GetAccountingSettings(request.ClubId, cancellationToken)).DismissCanteenHint();
            await context.SaveChangesAsync(cancellationToken);
            return default;
        }
    }
}

internal static class TaxLimits
{
    public static IReadOnlyList<TaxLimit> Of(AccountingSettings settings, AccountingRegion region, IReadOnlyCollection<AccountingCategory> categories)
        => settings.TaxLimits ?? TaxLimitDefaults.For(region.Country, categories);
}

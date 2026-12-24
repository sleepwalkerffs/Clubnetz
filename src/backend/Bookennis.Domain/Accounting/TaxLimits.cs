using System.Globalization;
using Bookennis.Domain.Exceptions;
using Bookennis.Domain.User;

namespace Bookennis.Domain.Accounting;

/// <summary>
/// A limit of the tax rules for clubs. The built-in ones are named and explained by the app, <see cref="Custom"/> by the club itself.
/// Keep in sync with <c>Bookennis.Shared.Controller.Accounting.TaxLimitKind</c>.
/// </summary>
public enum TaxLimitKind
{
    Custom = 0,

    /// <summary>Austria: turnover of the operations that harm the tax privileges (§ 45a BAO).</summary>
    AustriaHarmfulTurnover = 1,

    /// <summary>Austria: turnover of the small canteen (Vereinsrichtlinien).</summary>
    AustriaCanteenTurnover = 2,

    /// <summary>Austria: days the small canteen is open.</summary>
    AustriaCanteenDays = 3,

    /// <summary>Austria: hours of small club parties (§ 45 Abs. 1a BAO).</summary>
    AustriaPartyHours = 4,

    /// <summary>Austria: profit allowance for clubs (§ 23 KStG).</summary>
    AustriaProfit = 5,

    /// <summary>Austria: small business for VAT (§ 6 Abs. 1 Z 27 UStG).</summary>
    AustriaSmallBusiness = 6,

    /// <summary>Austria: income or expenses that ask for double-entry accounting (§ 22 VerG), two years in a row.</summary>
    AustriaDoubleEntry = 7,

    /// <summary>Germany: business income of the club (§ 64 Abs. 3 AO).</summary>
    GermanyBusinessIncome = 20,

    /// <summary>Germany: income of sports events (§ 67a AO).</summary>
    GermanySportsEvents = 21,

    /// <summary>Germany: small business for VAT, the turnover of the year before (§ 19 UStG).</summary>
    GermanySmallBusinessNextYear = 22,

    /// <summary>Germany: small business for VAT, the turnover of the current year (§ 19 UStG).</summary>
    GermanySmallBusiness = 23,

    /// <summary>Switzerland: turnover of non-profit sports clubs for VAT (Art. 10 MWSTG).</summary>
    SwitzerlandVatTurnover = 40,

    /// <summary>Switzerland: profit of clubs with an ideal purpose (Art. 66a DBG).</summary>
    SwitzerlandProfit = 41,
}

/// <summary>What is compared with the limit. Keep in sync with <c>Bookennis.Shared.Controller.Accounting.TaxLimitMeasure</c>.</summary>
public enum TaxLimitMeasure
{
    /// <summary>The income of the categories that count.</summary>
    Income = 0,

    /// <summary>Income minus expenses of the categories that count.</summary>
    Profit = 1,

    /// <summary>The larger one of income and expenses.</summary>
    IncomeOrExpense = 2,

    /// <summary>Days, entered by hand.</summary>
    Days = 3,

    /// <summary>Hours, entered by hand.</summary>
    Hours = 4,
}

/// <summary>Keep in sync with <c>Bookennis.Shared.Controller.Accounting.TaxLimitPeriod</c>.</summary>
public enum TaxLimitPeriod
{
    FiscalYear = 0,
    CalendarYear = 1,
}

/// <summary>
/// A limit the treasurer wants to be warned about. Amounts are compared with what is booked (gross). It never says whether the club has to
/// pay tax: it says when to talk to the tax adviser.
/// </summary>
public record TaxLimit
{
    public const int MaxLimits = 30;
    public const int MaxNameLength = 80;
    public const long MaxLimit = 100_000_000_00;

    /// <summary>Stays the same when the limit is changed: the numbers entered by hand belong to it.</summary>
    public string Key { get; init; } = "";

    public TaxLimitKind Kind { get; init; }

    /// <summary>Only for <see cref="TaxLimitKind.Custom"/>.</summary>
    public string? Name { get; init; }

    /// <summary>Cents, or days/hours.</summary>
    public long Limit { get; init; }

    public int WarnPercent { get; init; } = 80;
    public TaxLimitMeasure Measure { get; init; }
    public TaxLimitPeriod Period { get; init; }
    public bool IsActive { get; init; } = true;

    /// <summary>The categories that count: all of these spheres ...</summary>
    public List<TaxSphere> Spheres { get; init; } = [];

    /// <summary>... and these.</summary>
    public List<int> CategoryIds { get; init; } = [];

    /// <summary>2: the limit only matters when it is passed in this and the year before.</summary>
    public int ConsecutiveYears { get; init; } = 1;

    public bool IsManual => Measure is TaxLimitMeasure.Days or TaxLimitMeasure.Hours;

    public bool Counts(AccountingCategory category) => Spheres.Contains(category.TaxSphere) || CategoryIds.Contains(category.Id);

    /// <summary>The limit with trimmed texts; throws when something is missing.</summary>
    public TaxLimit Checked()
    {
        var name = Kind == TaxLimitKind.Custom ? Name?.Trim() : null;
        // A limit that is switched off may wait for its categories
        if (!Enum.IsDefined(Kind) || !Enum.IsDefined(Measure) || !Enum.IsDefined(Period) || Spheres.Any(s => !Enum.IsDefined(s))
            || string.IsNullOrWhiteSpace(Key) || Key.Length > 60
            || Kind == TaxLimitKind.Custom && (string.IsNullOrEmpty(name) || name.Length > MaxNameLength)
            || Limit is <= 0 or > MaxLimit || WarnPercent is < 1 or > 100 || ConsecutiveYears is < 1 or > 2
            || IsActive && !IsManual && Spheres.Count == 0 && CategoryIds.Count == 0)
            throw new PreconditionException(AccountingErrorCode.AccountingTaxLimitInvalid, [MaxNameLength.ToString(CultureInfo.InvariantCulture)], "Invalid tax limit.");

        return this with { Name = name, Spheres = IsManual ? [] : Spheres.Distinct().ToList(), CategoryIds = IsManual ? [] : CategoryIds.Distinct().ToList() };
    }
}

/// <summary>Days or hours of a year, entered by hand.</summary>
public record TaxLimitValue(string Key, int Year, int Value);

/// <summary>What a club gets until it changes something: the limits of its country, as of 2026. A US club has none.</summary>
public static class TaxLimitDefaults
{
    public static List<TaxLimit> For(Country country, IReadOnlyCollection<AccountingCategory> categories)
    {
        List<TaxSphere> harmful = [TaxSphere.CommercialOperation];
        List<TaxSphere> business = [TaxSphere.AuxiliaryOperation, TaxSphere.CommercialOperation];
        List<TaxSphere> everything = [TaxSphere.NonProfit, TaxSphere.AssetManagement, TaxSphere.AuxiliaryOperation, TaxSphere.CommercialOperation];
        var canteen = categories.Where(c => c.Kind == AccountingCategoryKind.Income && IsCanteen(c)).Select(c => c.Id).ToList();
        var events = categories.Where(c => c.Kind == AccountingCategoryKind.Income && NameHas(c, "turnier", "tournament", "sportveranstaltung")).Select(c => c.Id).ToList();

        static TaxLimit Amount(TaxLimitKind kind, int amount, TaxLimitPeriod period, List<TaxSphere> spheres, TaxLimitMeasure measure = TaxLimitMeasure.Income)
            => new() { Key = kind.ToString(), Kind = kind, Limit = amount * 100L, Period = period, Spheres = spheres, Measure = measure };
        static TaxLimit Count(TaxLimitKind kind, int count, TaxLimitMeasure measure)
            => new() { Key = kind.ToString(), Kind = kind, Limit = count, Period = TaxLimitPeriod.CalendarYear, Measure = measure };

        return country switch
        {
            Country.Austria =>
            [
                Amount(TaxLimitKind.AustriaHarmfulTurnover, 100_000, TaxLimitPeriod.CalendarYear, harmful),
                // Without a canteen category the club picks one itself
                Amount(TaxLimitKind.AustriaCanteenTurnover, 30_000, TaxLimitPeriod.CalendarYear, []) with { CategoryIds = canteen, IsActive = canteen.Count > 0 },
                Count(TaxLimitKind.AustriaCanteenDays, 52, TaxLimitMeasure.Days),
                Count(TaxLimitKind.AustriaPartyHours, 72, TaxLimitMeasure.Hours),
                Amount(TaxLimitKind.AustriaProfit, 10_000, TaxLimitPeriod.FiscalYear, harmful, TaxLimitMeasure.Profit),
                Amount(TaxLimitKind.AustriaSmallBusiness, 55_000, TaxLimitPeriod.CalendarYear, business),
                Amount(TaxLimitKind.AustriaDoubleEntry, 1_000_000, TaxLimitPeriod.FiscalYear, everything, TaxLimitMeasure.IncomeOrExpense) with { ConsecutiveYears = 2 },
            ],
            Country.Germany =>
            [
                Amount(TaxLimitKind.GermanyBusinessIncome, 50_000, TaxLimitPeriod.CalendarYear, harmful),
                Amount(TaxLimitKind.GermanySportsEvents, 50_000, TaxLimitPeriod.CalendarYear, []) with { CategoryIds = events, IsActive = events.Count > 0 },
                Amount(TaxLimitKind.GermanySmallBusinessNextYear, 25_000, TaxLimitPeriod.CalendarYear, [TaxSphere.AssetManagement, .. business]),
                Amount(TaxLimitKind.GermanySmallBusiness, 100_000, TaxLimitPeriod.CalendarYear, [TaxSphere.AssetManagement, .. business]),
            ],
            Country.Switzerland =>
            [
                Amount(TaxLimitKind.SwitzerlandVatTurnover, 250_000, TaxLimitPeriod.CalendarYear, [TaxSphere.AssetManagement, .. business]),
                Amount(TaxLimitKind.SwitzerlandProfit, 20_000, TaxLimitPeriod.FiscalYear, everything, TaxLimitMeasure.Profit),
            ],
            _ => [],
        };
    }

    /// <summary>The canteen or clubhouse, by its name.</summary>
    public static bool IsCanteen(AccountingCategory category) => NameHas(category, "kantine", "canteen", "clubhaus", "clubhouse");

    private static bool NameHas(AccountingCategory category, params string[] words)
        => words.Any(w => category.Name.Contains(w, StringComparison.OrdinalIgnoreCase));
}

/// <summary>Keep in sync with <c>Bookennis.Shared.Controller.Accounting.TaxLimitState</c>.</summary>
public enum TaxLimitState
{
    Ok = 0,

    /// <summary>At or above the warning level.</summary>
    Near = 1,

    /// <summary>Above the limit (with two years: in both).</summary>
    Reached = 2,
}

public static class TaxLimitMath
{
    public static TaxLimitState State(TaxLimit limit, long value, long previousValue)
    {
        var above = value > limit.Limit;
        if (above && (limit.ConsecutiveYears < 2 || previousValue > limit.Limit))
            return TaxLimitState.Reached;
        return above || value * 100 >= limit.Limit * limit.WarnPercent ? TaxLimitState.Near : TaxLimitState.Ok;
    }
}

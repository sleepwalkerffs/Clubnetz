using System.Runtime.InteropServices;
using Bookennis.Domain.Base;
using Bookennis.Domain.Exceptions;

namespace Bookennis.Domain.Billing;

/// <summary>What one module costs per court and year (gross incl. VAT, cents).</summary>
public record ModulePrice(ClubModule Module, long PerCourtCents);

/// <summary>
/// The price of each court from <see cref="FromCourt"/> on (per court and year, incl. VAT, cents), until the next tier starts. The tiers
/// are graduated: with tiers from court 1 (59 €) and court 4 (49 €), 5 courts cost 3 × 59 € + 2 × 49 €.
/// </summary>
public record CourtTier(int FromCourt, long PerCourtCents);

/// <summary>
/// Several modules for less than their single prices (per court and year, incl. VAT, cents). <see cref="Key"/> stays the same across
/// versions of the price list, so a package can be recognised on invoices of different years.
/// </summary>
public record BillingPackage(string Key, string NameEn, string NameDe, List<ClubModule> Modules, long PerCourtCents, int SortOrder)
{
    public virtual bool Equals(BillingPackage? other)
        => other is not null && Key == other.Key && NameEn == other.NameEn && NameDe == other.NameDe && PerCourtCents == other.PerCourtCents
           && SortOrder == other.SortOrder && Modules.SequenceEqual(other.Modules);

    public override int GetHashCode() => HashCode.Combine(Key, NameEn, NameDe, PerCourtCents, SortOrder, Modules.Count);
}

/// <summary>
/// One version of the prices of the platform (incl. VAT, in <see cref="Currency"/>). The version that is valid on a day is the one with the
/// latest <see cref="ValidFrom"/> on or before it. New subscriptions take the valid version and keep it for
/// <see cref="PriceGuaranteeYears"/> years (price guarantee); a version that subscriptions or invoices use can't be changed any more,
/// the platform administrator makes a new version instead.
/// </summary>
[Guid("8B1F2C6A-3D4E-4A7B-9E52-6C0D1A2B3F48")]
public class BillingPriceList : DomainEntity, IAggregateRoot
{
    public const long MaxPriceCents = 10_000_000;
    public const int MaxNameLength = 60;
    public const int MaxKeyLength = 40;
    /// <summary>The cheapest selection tries every combination of packages (2^n): kept small, the price calculator is public.</summary>
    public const int MaxPackages = 10;
    public const int MaxCourtTiers = 10;
    public const string DefaultCurrency = "eur";

#pragma warning disable CS8618
    private BillingPriceList() { }
#pragma warning restore CS8618

    public BillingPriceList(DateOnly validFrom, PriceData data)
    {
        ValidFrom = validFrom;
        Currency = DefaultCurrency;
        Update(data);
    }

    public record PriceData(
        long LicenseCents,
        IReadOnlyList<CourtTier> CourtTiers,
        long PerMemberCents,
        int FirstYearDiscountPercent,
        int PriceGuaranteeYears,
        IReadOnlyList<ModulePrice> ModulePrices,
        IReadOnlyList<BillingPackage> Packages);

    public DateOnly ValidFrom { get; private set; }
    public string Currency { get; private set; }

    /// <summary>The license: every club pays it once a year, however many courts and members it has.</summary>
    public long LicenseCents { get; private set; }

    /// <summary>
    /// The basis (booking planner and everything that is not a module) per court and year, cheaper from a number of courts on. Sorted,
    /// the first tier starts at court 1.
    /// </summary>
    public List<CourtTier> CourtTiers { get; private set; } = [];

    /// <summary>Per registered member and year.</summary>
    public long PerMemberCents { get; private set; }

    /// <summary>Discount in the year a club starts (a whole invoice of that year, percent).</summary>
    public int FirstYearDiscountPercent { get; private set; }

    /// <summary>How many calendar years a subscription keeps this version (the year it starts in counts).</summary>
    public int PriceGuaranteeYears { get; private set; }

    public List<ModulePrice> ModulePrices { get; private set; } = [];
    public List<BillingPackage> Packages { get; private set; } = [];

    public long PriceOf(ClubModule module) => ModulePrices.FirstOrDefault(p => p.Module == module)?.PerCourtCents ?? 0;

    public void SetValidFrom(DateOnly validFrom) => ValidFrom = validFrom;

    public void Update(PriceData data)
    {
        EnsurePrice(data.LicenseCents);
        EnsurePrice(data.PerMemberCents);
        EnsurePercent(data.FirstYearDiscountPercent);
        var courtTiers = NormalizeCourtTiers(data.CourtTiers);
        if (data.PriceGuaranteeYears is < 1 or > 10)
            throw new PreconditionException(BillingErrorCode.BillingInvalidPercent, "The price guarantee must be between 1 and 10 years.");

        // Every module gets a price; a module that is missing costs nothing
        var modulePrices = ClubModules.All
            .Select(m => new ModulePrice(m, data.ModulePrices.LastOrDefault(p => p.Module == m)?.PerCourtCents ?? 0))
            .ToList();
        foreach (var price in modulePrices)
            EnsurePrice(price.PerCourtCents);

        if (data.Packages.Count > MaxPackages)
            throw new PreconditionException(BillingErrorCode.BillingInvalidPackage, "Too many packages.");

        var packages = new List<BillingPackage>();
        foreach (var package in data.Packages)
        {
            var key = package.Key.Trim().ToLowerInvariant();
            var modules = ClubModules.Normalize(package.Modules);
            if (key.Length is 0 or > MaxKeyLength || !key.All(c => char.IsAsciiLetterOrDigit(c) || c == '-')
                || string.IsNullOrWhiteSpace(package.NameEn) || string.IsNullOrWhiteSpace(package.NameDe)
                || package.NameEn.Trim().Length > MaxNameLength || package.NameDe.Trim().Length > MaxNameLength
                || modules.Count < 2 || package.Modules.Any(m => !ClubModules.IsKnown(m)))
            {
                throw new PreconditionException(BillingErrorCode.BillingInvalidPackage, "A package needs a key, a name in both languages and at least two modules.");
            }

            EnsurePrice(package.PerCourtCents);
            if (packages.Any(p => p.Key == key))
                throw new PreconditionException(BillingErrorCode.BillingDuplicatePackage, [key], "Two packages have the same key.");

            packages.Add(new BillingPackage(key, package.NameEn.Trim(), package.NameDe.Trim(), modules, package.PerCourtCents, package.SortOrder));
        }

        LicenseCents = data.LicenseCents;
        CourtTiers = courtTiers;
        PerMemberCents = data.PerMemberCents;
        FirstYearDiscountPercent = data.FirstYearDiscountPercent;
        PriceGuaranteeYears = data.PriceGuaranteeYears;
        ModulePrices = modulePrices;
        Packages = packages.OrderBy(p => p.SortOrder).ThenBy(p => p.Key).ToList();
    }

    public PriceData ToData() => new(LicenseCents, CourtTiers, PerMemberCents, FirstYearDiscountPercent, PriceGuaranteeYears, ModulePrices, Packages);

    /// <summary>Sorted by the first court; the first tier starts at court 1, no two tiers start at the same court.</summary>
    private static List<CourtTier> NormalizeCourtTiers(IReadOnlyList<CourtTier> tiers)
    {
        var sorted = tiers.OrderBy(t => t.FromCourt).ToList();
        if (sorted.Count is 0 or > MaxCourtTiers || sorted[0].FromCourt != 1
            || sorted.Zip(sorted.Skip(1)).Any(pair => pair.First.FromCourt >= pair.Second.FromCourt || pair.Second.PerCourtCents > pair.First.PerCourtCents)
            || sorted[^1].FromCourt > BillingCalculator.MaxCourts)
        {
            throw new PreconditionException(BillingErrorCode.BillingInvalidCourtTiers, [MaxCourtTiers.ToString(), BillingCalculator.MaxCourts.ToString()], "Invalid court tiers.");
        }

        foreach (var tier in sorted)
            EnsurePrice(tier.PerCourtCents);
        return sorted;
    }

    /// <summary>The version valid on <paramref name="day"/>: the latest that starts on or before it.</summary>
    public static BillingPriceList? ValidOn(IEnumerable<BillingPriceList> priceLists, DateOnly day)
        => priceLists.Where(p => p.ValidFrom <= day).OrderByDescending(p => p.ValidFrom).FirstOrDefault();

    internal static void EnsurePrice(long cents)
    {
        if (cents is < 0 or > MaxPriceCents)
            throw new PreconditionException(BillingErrorCode.BillingInvalidPrice, "Invalid price.");
    }

    internal static void EnsurePercent(int percent)
    {
        if (percent is < 0 or > 100)
            throw new PreconditionException(BillingErrorCode.BillingInvalidPercent, "Invalid percentage.");
    }

    /// <summary>The prices of the first version (price model B2 of 12 December 2026, euros incl. VAT).</summary>
    public static PriceData Initial => new(
        LicenseCents: 20000,
        CourtTiers: [new(1, 5900), new(4, 4900), new(7, 3900), new(10, 2900)],
        PerMemberCents: 50,
        FirstYearDiscountPercent: 20,
        PriceGuaranteeYears: 3,
        ModulePrices:
        [
            new(ClubModule.Statistics, 600),
            new(ClubModule.SubscriptionPlanner, 600),
            new(ClubModule.Clubhouse, 600),
            new(ClubModule.MemberManagement, 900),
            new(ClubModule.OnlinePayments, 900),
            new(ClubModule.Accounting, 900),
        ],
        Packages:
        [
            new("clubleben", "Club life", "Clubleben", [ClubModule.Statistics, ClubModule.SubscriptionPlanner, ClubModule.Clubhouse], 1500, 1),
            new("verwaltung", "Administration", "Verwaltung", [ClubModule.MemberManagement, ClubModule.OnlinePayments, ClubModule.Accounting], 2400, 2),
            new("komplett", "Complete", "Komplett", [.. ClubModules.All], 3600, 3),
        ]);
}

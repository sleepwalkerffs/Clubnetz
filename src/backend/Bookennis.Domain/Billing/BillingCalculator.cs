using Bookennis.Domain.Exceptions;

namespace Bookennis.Domain.Billing;

/// <summary>The cheapest way to get a set of modules: packages plus single modules (per court and year).</summary>
public record BillingSelection(IReadOnlyList<BillingPackage> Packages, IReadOnlyList<ClubModule> SingleModules, IReadOnlyList<ClubModule> Modules, long PerCourtCents);

/// <summary>The courts of one tier: <see cref="Courts"/> courts from court <see cref="FromCourt"/> on, at <see cref="PerCourtCents"/> each.</summary>
public record CourtTierShare(int FromCourt, int Courts, long PerCourtCents)
{
    public int ToCourt => FromCourt + Courts - 1;
    public long AmountCents => Courts * PerCourtCents;
}

/// <summary>
/// The list price of one year (gross incl. VAT, cents): the license + the courts (graduated by the court tiers) + courts × modules +
/// members × price per member. <see cref="Selection"/> may cover more modules than were asked for, when a package is not dearer than the
/// single modules.
/// </summary>
public record BillingYearPrice(int Courts, int Members, BillingSelection Selection, long LicenseCents, IReadOnlyList<CourtTierShare> CourtTiers,
    long MembersCents)
{
    /// <summary>The basis of all courts, tier by tier.</summary>
    public long CourtsCents => CourtTiers.Sum(t => t.AmountCents);

    /// <summary>The modules: courts × the price per court of the selection.</summary>
    public long ModulesCents => Courts * Selection.PerCourtCents;

    public long ListPriceCents => LicenseCents + CourtsCents + ModulesCents + MembersCents;
}

/// <summary>Everything about prices that is arithmetic. Amounts are cents, rounded half away from zero.</summary>
public static class BillingCalculator
{
    public const int MaxCourts = 200;
    public const int MaxMembers = 100_000;

    /// <summary>
    /// The cheapest combination of packages and single modules that covers <paramref name="modules"/>. On equal prices the
    /// combination with more modules wins (the club gets more for the same money), then the one with fewer packages.
    /// </summary>
    public static BillingSelection Select(BillingPriceList priceList, IEnumerable<ClubModule> modules)
    {
        var wanted = ClubModules.Normalize(modules);
        if (wanted.Count == 0)
            return new BillingSelection([], [], [], 0);

        // Only packages that contain a wanted module can help
        var candidates = priceList.Packages.Where(p => p.Modules.Any(wanted.Contains)).ToList();

        BillingSelection? best = null;
        for (var mask = 0; mask < 1 << candidates.Count; mask++)
        {
            var packages = candidates.Where((_, i) => (mask & (1 << i)) != 0).ToList();
            var covered = packages.SelectMany(p => p.Modules).ToHashSet();
            var singles = wanted.Where(m => !covered.Contains(m)).ToList();
            var cost = packages.Sum(p => p.PerCourtCents) + singles.Sum(priceList.PriceOf);
            var all = ClubModules.Normalize(covered.Concat(singles));

            var selection = new BillingSelection(packages, singles, all, cost);
            if (best is null
                || cost < best.PerCourtCents
                || (cost == best.PerCourtCents && all.Count > best.Modules.Count)
                || (cost == best.PerCourtCents && all.Count == best.Modules.Count && packages.Count < best.Packages.Count))
            {
                best = selection;
            }
        }

        return best!;
    }

    public static BillingYearPrice YearPrice(BillingPriceList priceList, int courts, int members, IEnumerable<ClubModule> modules)
    {
        EnsureCounts(courts, members);
        var selection = Select(priceList, modules);
        return new BillingYearPrice(courts, members, selection, priceList.LicenseCents, CourtTiers(priceList, courts), members * priceList.PerMemberCents);
    }

    /// <summary>How <paramref name="courts"/> courts fall into the court tiers of the price list (tiers without a court are left out).</summary>
    public static List<CourtTierShare> CourtTiers(BillingPriceList priceList, int courts)
    {
        var shares = new List<CourtTierShare>();
        var tiers = priceList.CourtTiers;
        for (var i = 0; i < tiers.Count && tiers[i].FromCourt <= courts; i++)
        {
            var to = i + 1 < tiers.Count ? Math.Min(courts, tiers[i + 1].FromCourt - 1) : courts;
            shares.Add(new CourtTierShare(tiers[i].FromCourt, to - tiers[i].FromCourt + 1, tiers[i].PerCourtCents));
        }

        return shares;
    }

    public static void EnsureCounts(int courts, int members)
    {
        if (courts is < 0 or > MaxCourts)
            throw new PreconditionException(BillingErrorCode.BillingInvalidCourtCount, [MaxCourts.ToString()], "Invalid number of courts.");
        if (members is < 0 or > MaxMembers)
            throw new PreconditionException(BillingErrorCode.BillingInvalidMemberCount, [MaxMembers.ToString()], "Invalid number of members.");
    }

    /// <summary>Months of the calendar year that are left, counting the month of <paramref name="day"/> (1-12).</summary>
    public static int MonthsLeft(DateOnly day) => 13 - day.Month;

    /// <summary>The part of a yearly amount for <paramref name="months"/> months.</summary>
    public static long ShareOfYear(long yearCents, int months) => months >= 12 ? yearCents : Round(yearCents * (decimal)months / 12);

    public static long PercentOf(long cents, int percent) => Round(cents * (decimal)percent / 100);

    private static long Round(decimal cents) => (long)Math.Round(cents, MidpointRounding.AwayFromZero);
}

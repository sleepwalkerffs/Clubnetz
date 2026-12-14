using System.Globalization;
using Bookennis.Client.Localization.Components.Billing;
using Bookennis.Client.Localization.Pages.Billing;
using Bookennis.Shared.Controller.Billing;
using Bookennis.Shared.Utils;
using Microsoft.Extensions.Localization;

namespace Bookennis.Client.Components.Billing;

/// <summary>
/// How the billing pages (club, admin panel, public price page) write modules, packages, amounts and invoice lines, so they all read the same.
/// Amounts are cents in the currency of the price list, including VAT.
/// </summary>
public static class BillingFormat
{
    private static bool German => CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "de";

    public static string Money(long cents, string currency) => RegionalCulture.Current.Money(cents, currency);

    public static string ModuleName(IStringLocalizer<ModulesLocale> locale, ClubModule module) => locale[$"Module_{module}"];

    public static string ModuleEmoji(IStringLocalizer<ModulesLocale> locale, ClubModule module) => locale[$"ModuleEmoji_{module}"];

    public static string ModuleDescription(IStringLocalizer<ModulesLocale> locale, ClubModule module) => locale[$"ModuleDesc_{module}"];

    /// <summary>The name of a package in the language of the UI.</summary>
    public static string PackageName(BillingPackageDto package) => German ? package.NameDe : package.NameEn;

    /// <summary>The name of a package by its key (the key itself when the price list doesn't know it).</summary>
    public static string PackageName(PriceListDto? priceList, string key)
        => priceList?.Packages.FirstOrDefault(p => p.Key == key) is { } package ? PackageName(package) : key;

    /// <summary>What a module costs per court and year in the price list (0 when it has no price).</summary>
    public static long ModulePrice(PriceListDto priceList, ClubModule module)
        => priceList.ModulePrices.FirstOrDefault(p => p.Module == module)?.PerCourtCents ?? 0;

    /// <summary>The modules in the order of the enum (the order of the pages).</summary>
    public static IEnumerable<ClubModule> Ordered(IEnumerable<ClubModule> modules) => modules.Distinct().Order();

    /// <summary>"Club life + Accounting": the packages, then the modules no package of the list covers.</summary>
    public static string ModulesText(IStringLocalizer<ModulesLocale> modulesLocale, PriceListDto? priceList, IEnumerable<string> packageKeys, IEnumerable<ClubModule> modules)
    {
        var keys = packageKeys.ToList();
        var covered = keys.SelectMany(k => priceList?.Packages.FirstOrDefault(p => p.Key == k)?.Modules ?? []).ToHashSet();
        return string.Join(" + ", keys.Select(k => PackageName(priceList, k))
            .Concat(Ordered(modules).Where(m => !covered.Contains(m)).Select(m => ModuleName(modulesLocale, m))));
    }

    /// <summary>
    /// The court prices of a price list as words: "courts 1–3 €59.00 each, courts 4–6 €49.00 each, from court 10 €29.00 each" (the money
    /// alone when there is one tier).
    /// </summary>
    public static string CourtTiersText(IStringLocalizer<BillingLocale> locale, IReadOnlyList<CourtTierDto> tiers, string currency)
    {
        if (tiers.Count == 1)
            return Money(tiers[0].PerCourtCents, currency);

        return string.Join(", ", tiers.Select((tier, i) =>
        {
            var price = Money(tier.PerCourtCents, currency);
            if (i == tiers.Count - 1)
                return string.Format(locale["TierFrom"], tier.FromCourt, price);
            var to = tiers[i + 1].FromCourt - 1;
            return to == tier.FromCourt
                ? string.Format(locale["TierOne"], tier.FromCourt, price)
                : string.Format(locale["TierRange"], tier.FromCourt, to, price);
        }));
    }

    /// <summary>"Courts 4–6" or "Court 4": the courts of a tier.</summary>
    public static string CourtRange(IStringLocalizer<BillingLocale> locale, int fromCourt, int courts)
        => courts == 1
            ? string.Format(locale["CourtRangeOne"], fromCourt)
            : string.Format(locale["CourtRange"], fromCourt, fromCourt + courts - 1);

    /// <summary>"Courts 4–6: 3 courts × €49.00": the courts of one tier in an invoice or quote.</summary>
    public static string CourtTierLine(IStringLocalizer<BillingLocale> locale, int fromCourt, int courts, long perCourtCents, string currency)
        => Counted(locale, "Line_Courts", courts, Money(perCourtCents, currency), CourtRange(locale, fromCourt, courts));

    /// <summary>"Club life: 4 courts × €15.00": the modules of all courts in an invoice or quote.</summary>
    public static string ModulesLine(IStringLocalizer<BillingLocale> locale, string modules, int courts, long perCourtCents, string currency)
        => Counted(locale, "Line_Modules", courts, Money(perCourtCents, currency), modules);

    /// <summary>A line of an invoice or preview as a sentence, e.g. "Courts 1–3: 3 courts × €59.00" or "Discount −20 %".</summary>
    public static string LineText(IStringLocalizer<BillingLocale> locale, IStringLocalizer<ModulesLocale> modulesLocale, BillingInvoiceLineDto line, PriceListDto? priceList, string currency)
    {
        var unit = Money(line.UnitCents, currency);
        var modules = ModulesText(modulesLocale, priceList, line.PackageKeys, line.Modules);
        var basisAndModules = modules.Length == 0 ? locale["Basis"].Value : $"{locale["Basis"]} + {modules}";

        var text = line.Kind switch
        {
            BillingLineKind.License => locale["Line_License"].Value,
            BillingLineKind.Courts => line.FromCourt is { } from
                ? CourtTierLine(locale, from, line.Quantity, line.UnitCents, currency)
                : Counted(locale, "Line_Courts", line.Quantity, unit, locale["Basis"].Value),
            BillingLineKind.Modules => ModulesLine(locale, modules, line.Quantity, line.UnitCents, currency),
            BillingLineKind.Members => Counted(locale, "Line_Members", line.Quantity, unit),
            BillingLineKind.PartOfYear => string.Format(locale["Line_PartOfYear"], line.Months ?? line.Quantity),
            BillingLineKind.FirstYearDiscount => string.Format(locale["Line_FirstYearDiscount"], line.Percent ?? 0),
            BillingLineKind.ClubDiscount => string.Format(locale["Line_ClubDiscount"], line.Percent ?? 0),
            BillingLineKind.Credit => locale["Line_Credit"].Value,
            BillingLineKind.AddedModules => Counted(locale, "Line_AddedModules", line.Quantity, unit, modules),
            BillingLineKind.AddedCourts => Counted(locale, "Line_AddedCourts", line.Quantity, unit, basisAndModules),
            BillingLineKind.AddedMembers => Counted(locale, "Line_AddedMembers", line.Quantity, line.Year?.ToString(CultureInfo.InvariantCulture) ?? ""),
            _ => line.Kind.ToString(),
        };

        // Added modules and courts are charged for the months left of the year
        if (line is { Kind: BillingLineKind.AddedModules or BillingLineKind.AddedCourts, Months: { } months and < 12 })
            text += $" · {string.Format(locale["Line_Months"], months)}";

        return text;
    }

    /// <summary>The text of <paramref name="key"/> (or <paramref name="key"/> + "One" for 1) with the count as {0} and the rest as {1}, {2}.</summary>
    private static string Counted(IStringLocalizer<BillingLocale> locale, string key, int count, params object[] rest)
        => string.Format(locale[count == 1 ? key + "One" : key], [count, .. rest]);

    /// <summary>A date of the billing (calendar dates, no time zone).</summary>
    public static string Date(DateOnly date) => date.ToString("d", CultureInfo.CurrentCulture);
}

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

    /// <summary>A line of an invoice or preview as a sentence, e.g. "6 courts × €64.00 (Basis + Club life)" or "Discount first year −50 %".</summary>
    public static string LineText(IStringLocalizer<BillingLocale> locale, IStringLocalizer<ModulesLocale> modulesLocale, BillingInvoiceLineDto line, PriceListDto? priceList, string currency)
    {
        var unit = Money(line.UnitCents, currency);
        var modules = ModulesText(modulesLocale, priceList, line.PackageKeys, line.Modules);
        var basisAndModules = modules.Length == 0 ? locale["Basis"].Value : $"{locale["Basis"]} + {modules}";

        var text = line.Kind switch
        {
            BillingLineKind.Courts => Counted(locale, "Line_Courts", line.Quantity, unit, basisAndModules),
            BillingLineKind.Members => Counted(locale, "Line_Members", line.Quantity, unit),
            BillingLineKind.Minimum => locale["Line_Minimum"].Value,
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

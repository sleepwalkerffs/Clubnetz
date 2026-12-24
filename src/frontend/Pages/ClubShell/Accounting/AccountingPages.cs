using MudBlazor;

namespace Bookennis.Client.Pages.ClubShell.Accounting;

/// <summary>The pages of the accounting. Each has its own address below <c>/clubs/{id}/finances</c> (<see cref="AccountingPages"/>).</summary>
public enum AccountingPage
{
    Overview,
    Entries,
    Receipts,
    Reconcile,
    Invoices,
    Budget,
    TaxLimits,
    Vat,
    Donations,
    Income,
    Assets,
    CostCenters,
    Years,
    Accounts,
    Categories,
    Options,
}

/// <summary>A page in the menu of the accounting.</summary>
/// <param name="Page">The page.</param>
/// <param name="Slug">The last part of its address, empty for the overview.</param>
/// <param name="Icon">The Material icon in front of the title.</param>
/// <param name="Label">The key of its title in <c>AccountingLocale</c>.</param>
public sealed record AccountingPageInfo(AccountingPage Page, string Slug, string Icon, string Label);

/// <summary>
/// The menu of the accounting: its groups (the key of the title in <c>AccountingLocale</c>, none for the overview) and their pages. The menu
/// search of the app uses the same list; a new page needs its words there (<c>Keywords_finances-{slug}</c> in <c>NavigationLocale</c>).
/// </summary>
public static class AccountingPages
{
    public static readonly IReadOnlyList<(string? Title, IReadOnlyList<AccountingPageInfo> Pages)> Groups =
    [
        (null,
        [
            new(AccountingPage.Overview, "", Icons.Material.Filled.Dashboard, "Tab_Overview"),
        ]),
        ("Group_Daily",
        [
            new(AccountingPage.Entries, "entries", Icons.Material.Filled.FormatListNumbered, "Tab_Entries"),
            new(AccountingPage.Receipts, "receipts", Icons.Material.Filled.Receipt, "Tab_Receipts"),
            new(AccountingPage.Reconcile, "reconcile", Icons.Material.Filled.AccountBalance, "Tab_Reconcile"),
            new(AccountingPage.Invoices, "invoices", Icons.Material.Filled.RequestQuote, "Tab_Invoices"),
        ]),
        ("Group_Planning",
        [
            new(AccountingPage.Budget, "budget", Icons.Material.Filled.TrackChanges, "Report_Budget"),
            new(AccountingPage.TaxLimits, "tax-limits", Icons.Material.Filled.Speed, "TaxLimits_Title"),
            new(AccountingPage.Vat, "vat", Icons.Material.Filled.Percent, "Report_Vat"),
            new(AccountingPage.Donations, "donations", Icons.Material.Filled.VolunteerActivism, "Report_Donations"),
        ]),
        ("Tab_Reports",
        [
            new(AccountingPage.Income, "income", Icons.Material.Filled.BarChart, "Report_IncomeStatement"),
            new(AccountingPage.Assets, "assets", Icons.Material.Filled.AccountBalanceWallet, "Report_MoneyAccounts"),
            new(AccountingPage.CostCenters, "cost-centers", Icons.Material.Filled.PieChart, "Report_CostCenters"),
        ]),
        ("Tab_Settings",
        [
            new(AccountingPage.Years, "years", Icons.Material.Filled.CalendarMonth, "Years_Title"),
            new(AccountingPage.Accounts, "accounts", Icons.Material.Filled.CreditCard, "Accounts_Title"),
            new(AccountingPage.Categories, "categories", Icons.Material.Filled.Sell, "Categories_Title"),
            new(AccountingPage.Options, "options", Icons.Material.Filled.Tune, "Options_Title"),
        ]),
    ];

    public static readonly IReadOnlyList<AccountingPageInfo> All = Groups.SelectMany(g => g.Pages).ToList();

    public static AccountingPageInfo Info(AccountingPage page) => All.First(p => p.Page == page);

    /// <summary>The page of an address, <c>null</c> when there is none.</summary>
    public static AccountingPage? Find(string? slug)
        => All.FirstOrDefault(p => string.Equals(p.Slug, slug ?? "", StringComparison.OrdinalIgnoreCase))?.Page;

    public static string Url(int clubId, AccountingPage page = AccountingPage.Overview)
        => Info(page).Slug is { Length: > 0 } slug ? $"/clubs/{clubId}/finances/{slug}" : $"/clubs/{clubId}/finances";

    /// <summary>
    /// VAT only for clubs that charge it; donors (addresses, birth dates) and the options only for who keeps the books. A US club has options
    /// only when receipts can be read.
    /// </summary>
    public static bool IsVisible(AccountingPage page, bool canManage, bool chargesVat, bool hasOptions) => page switch
    {
        AccountingPage.Vat => chargesVat,
        AccountingPage.Donations => canManage,
        AccountingPage.Options => canManage && hasOptions,
        _ => true,
    };
}

namespace Bookennis.Domain.Billing;

/// <summary>
/// The parts of Clubnetz a club books on top of the basis (booking planner, My Club, news, calendar, play requests).
/// Stored as numbers: never change or reuse a value. A copy with the same values lives in <c>Bookennis.Shared.Controller.Billing</c>.
/// </summary>
public enum ClubModule
{
    /// <summary>Club and own statistics, leaderboard, badges, trophies and the season review (Wrapped).</summary>
    Statistics = 0,

    /// <summary>Subscription planner (Abo-Planer) for shared winter courts.</summary>
    SubscriptionPlanner = 1,

    /// <summary>Clubhouse tabs (Clubheim &amp; Rechnungen).</summary>
    Clubhouse = 2,

    /// <summary>Member administration beyond the basics: roles, permissions, API keys, email export, membership plans and fees.</summary>
    MemberManagement = 3,

    /// <summary>Online payments: membership fees by Stripe, court sales, paying clubhouse tabs with SumUp.</summary>
    OnlinePayments = 4,

    /// <summary>Accounting (Buchhaltung): ledger, bank import, invoices, annual report.</summary>
    Accounting = 5,
}

/// <summary>Standard modules cost less per court than premium modules (see the price list).</summary>
public enum ModuleTier
{
    Standard = 0,
    Premium = 1,
}

public static class ClubModules
{
    public static readonly IReadOnlyList<ClubModule> All = Enum.GetValues<ClubModule>();

    public static ModuleTier Tier(this ClubModule module) => module switch
    {
        ClubModule.Statistics or ClubModule.SubscriptionPlanner or ClubModule.Clubhouse => ModuleTier.Standard,
        _ => ModuleTier.Premium,
    };

    public static bool IsKnown(ClubModule module) => Enum.IsDefined(module);

    /// <summary>Known modules, each once, in the order of the enum.</summary>
    public static List<ClubModule> Normalize(IEnumerable<ClubModule> modules)
        => modules.Where(IsKnown).Distinct().Order().ToList();
}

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

    /// <summary>
    /// The basis itself (booking, courts, members, seasons, events, news). Not a module that can be booked or priced: it comes with every
    /// subscription, and a club without an active basis grant is locked (only its admins reach billing and the courts). Only grants use it.
    /// </summary>
    Basis = 6,
}

/// <summary>Standard modules cost less per court than premium modules (see the price list).</summary>
public enum ModuleTier
{
    Standard = 0,
    Premium = 1,
}

public static class ClubModules
{
    /// <summary>The modules that can be booked, priced and put in packages: every value but <see cref="ClubModule.Basis"/>.</summary>
    public static readonly IReadOnlyList<ClubModule> All = Enum.GetValues<ClubModule>().Where(m => m != ClubModule.Basis).ToList();

    /// <summary>What a grant can give: the modules and the basis.</summary>
    public static readonly IReadOnlyList<ClubModule> Grantable = [ClubModule.Basis, .. All];

    public static ModuleTier Tier(this ClubModule module) => module switch
    {
        ClubModule.Statistics or ClubModule.SubscriptionPlanner or ClubModule.Clubhouse => ModuleTier.Standard,
        _ => ModuleTier.Premium,
    };

    /// <summary>A module that can be booked (never the basis).</summary>
    public static bool IsKnown(ClubModule module) => Enum.IsDefined(module) && module != ClubModule.Basis;

    /// <summary>A module or the basis: what a <see cref="ClubModuleGrant"/> can give.</summary>
    public static bool IsGrantable(ClubModule module) => Enum.IsDefined(module);

    /// <summary>Known (bookable) modules, each once, in the order of the enum; the basis is left out.</summary>
    public static List<ClubModule> Normalize(IEnumerable<ClubModule> modules)
        => modules.Where(IsKnown).Distinct().Order().ToList();
}

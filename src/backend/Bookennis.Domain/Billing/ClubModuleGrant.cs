using System.Runtime.InteropServices;
using Bookennis.Domain.Base;
using Bookennis.Domain.Exceptions;

namespace Bookennis.Domain.Billing;

/// <summary>Why a club has a module.</summary>
public enum ModuleGrantSource
{
    /// <summary>Paid with the subscription; runs until the end of the year the club paid for.</summary>
    Purchased = 0,

    /// <summary>Given for free by the platform administrator (a test, a favour, a pilot).</summary>
    Granted = 1,

    /// <summary>Given for free to a founding club.</summary>
    Founding = 2,

    /// <summary>The club existed before modules did and keeps what it had.</summary>
    Legacy = 3,

    /// <summary>A club of the public demo.</summary>
    Demo = 4,

    /// <summary>A new club tries Clubnetz (the basis for 30 days when it is created).</summary>
    Trial = 5,
}

/// <summary>
/// One module for one club for a period. A club has a module on a day when one of its grants for the module covers that day; when the
/// last grant ends, the module's pages are hidden and its data stays until it is booked again. Grants are never deleted, they end
/// (<see cref="End"/>), so the history shows what a club had.
/// </summary>
[Guid("5E0D8C41-7B2A-4F6E-9C13-2A8B4D7E6F10")]
public class ClubModuleGrant : TenantDomainEntity, IAggregateRoot
{
    public const int MaxNoteLength = 500;

#pragma warning disable CS8618
    private ClubModuleGrant() { }
#pragma warning restore CS8618

    public ClubModuleGrant(int clubId, ClubModule module, ModuleGrantSource source, DateOnly validFrom, DateOnly? validUntil, string? note, int? grantedByUserId, int? subscriptionId = null)
    {
        if (!ClubModules.IsGrantable(module))
            throw new PreconditionException(BillingErrorCode.BillingUnknownModule, "Unknown module.");

        ClubId = clubId;
        Module = module;
        Source = source;
        ValidFrom = validFrom;
        SetUntil(validUntil);
        Note = CleanNote(note);
        GrantedByUserId = grantedByUserId;
        SubscriptionId = subscriptionId;
    }

    public ClubModule Module { get; private set; }
    public ModuleGrantSource Source { get; private set; }

    /// <summary>First day (local day of the club).</summary>
    public DateOnly ValidFrom { get; private set; }

    /// <summary>Last day (local day of the club, inclusive). <c>null</c> = no end.</summary>
    public DateOnly? ValidUntil { get; private set; }

    public string? Note { get; private set; }

    /// <summary>The platform administrator who gave it; <c>null</c> for purchases, migrations and the demo.</summary>
    public int? GrantedByUserId { get; private set; }

    /// <summary>The subscription that pays for it (<see cref="ModuleGrantSource.Purchased"/> only).</summary>
    public int? SubscriptionId { get; private set; }

    /// <summary>Everything but a purchase: given by the platform administrator, a migration, the demo or the trial of a new club.</summary>
    public bool IsFree => Source != ModuleGrantSource.Purchased;

    /// <summary>Ended on or before its first day: it never gave anything (shown as revoked, not as a period).</summary>
    public bool IsRevoked => ValidUntil is { } until && until < ValidFrom;

    public bool IsActiveOn(DateOnly day) => ValidFrom <= day && (ValidUntil is null || day <= ValidUntil);

    /// <summary>Shares at least one day with the period <paramref name="from"/> to <paramref name="until"/> (<c>null</c> = no end).</summary>
    public bool Overlaps(DateOnly from, DateOnly? until)
        => !IsRevoked && ValidFrom <= (until ?? DateOnly.MaxValue) && from <= (ValidUntil ?? DateOnly.MaxValue);

    /// <summary>Not over on that day: active or starting later.</summary>
    public bool IsCurrentOrUpcoming(DateOnly day) => ValidUntil is null || (day <= ValidUntil && ValidFrom <= ValidUntil);

    /// <summary>Ends the grant on <paramref name="lastDay"/> (a grant that starts later ends before it starts). Never extends it.</summary>
    public void End(DateOnly lastDay)
    {
        if (ValidUntil is { } until && until <= lastDay)
            return;
        ValidUntil = lastDay < ValidFrom ? ValidFrom.AddDays(-1) : lastDay;
    }

    /// <summary>
    /// The platform administrator moves the last day of a free grant (longer or shorter, <c>null</c> = no end). The day before the first
    /// day revokes it. Purchases follow the subscription and are never changed like this.
    /// </summary>
    public void ChangeEnd(DateOnly? lastDay)
    {
        if (!IsFree)
            throw new PreconditionException(BillingErrorCode.BillingGrantNotFree, "A purchased grant follows the subscription.");
        if (lastDay is { } day && day < ValidFrom.AddDays(-1))
            throw new PreconditionException(BillingErrorCode.BillingGrantInvalidPeriod, "The grant ends before it starts.");
        ValidUntil = lastDay;
    }

    /// <summary>Moves the last day of a purchased grant to the end of the year that was paid for.</summary>
    public void ExtendUntil(DateOnly lastDay) => SetUntil(lastDay);

    private void SetUntil(DateOnly? validUntil)
    {
        if (validUntil is { } until && until < ValidFrom)
            throw new PreconditionException(BillingErrorCode.BillingGrantInvalidPeriod, "The grant ends before it starts.");
        ValidUntil = validUntil;
    }

    private static string? CleanNote(string? note)
    {
        note = string.IsNullOrWhiteSpace(note) ? null : note.Trim();
        if (note?.Length > MaxNoteLength)
            throw new PreconditionException(BillingErrorCode.BillingNoteTooLong, [MaxNoteLength.ToString()], "The note is too long.");
        return note;
    }
}

public static class ClubModuleGrants
{
    /// <summary>Whether the grants give the basis on <paramref name="day"/>: without it the club is locked.</summary>
    public static bool HasBasis(IEnumerable<ClubModuleGrant> grants, DateOnly day)
        => grants.Any(g => g.Module == ClubModule.Basis && g.IsActiveOn(day));

    /// <summary>The modules the grants give on <paramref name="day"/>. A module only counts while the basis is active.</summary>
    public static List<ClubModule> ActiveModules(IEnumerable<ClubModuleGrant> grants, DateOnly day)
    {
        var active = grants.Where(g => g.IsActiveOn(day)).ToList();
        return HasBasis(active, day) ? ClubModules.Normalize(active.Select(g => g.Module)) : [];
    }

    /// <summary>
    /// A new free grant of <paramref name="module"/> (or a free grant whose end moves, <paramref name="except"/>) must not share a day with
    /// another free grant of the module (change the end of that one instead), nor with a purchase (a gift starts after the paid period).
    /// Details of the error: the module and the last day of the grant in the way (ISO date, empty without an end).
    /// </summary>
    public static void EnsureFreeGrantFits(IEnumerable<ClubModuleGrant> grants, ClubModule module, DateOnly from, DateOnly? until, ClubModuleGrant? except = null)
    {
        var overlapping = grants.Where(g => g.Module == module && !ReferenceEquals(g, except) && g.Overlaps(from, until)).ToList();

        if (overlapping.Where(g => !g.IsFree).OrderByDescending(g => g.ValidUntil ?? DateOnly.MaxValue).FirstOrDefault() is { } purchase)
            throw new PreconditionException(BillingErrorCode.BillingGrantOverlapsPurchase, [module.ToString(), IsoDate(purchase.ValidUntil)],
                $"{module} is booked until {purchase.ValidUntil}: a free grant can only start after that.");

        if (overlapping.Where(g => g.IsFree).OrderByDescending(g => g.ValidUntil ?? DateOnly.MaxValue).FirstOrDefault() is { } free)
            throw new PreconditionException(BillingErrorCode.BillingGrantOverlapsFreeGrant, [module.ToString(), IsoDate(free.ValidUntil)],
                $"{module} is free until {free.ValidUntil?.ToString() ?? "further notice"} already: change the end of that grant instead.");
    }

    /// <summary>
    /// The days a grant gains when its last day moves from <paramref name="oldUntil"/> to <paramref name="newUntil"/> (<c>null</c> = no end):
    /// <c>null</c> when it ends up revoked or the end moves earlier (nothing new can collide).
    /// </summary>
    public static (DateOnly From, DateOnly? Until)? AddedDays(DateOnly validFrom, DateOnly? oldUntil, DateOnly? newUntil)
    {
        if (newUntil is { } until && until < validFrom)
            return null;
        if (oldUntil is null || (newUntil is { } later && later <= oldUntil))
            return null;
        var from = oldUntil.Value < validFrom ? validFrom : oldUntil.Value.AddDays(1);
        return (from, newUntil);
    }

    private static string IsoDate(DateOnly? day) => day?.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture) ?? "";
}

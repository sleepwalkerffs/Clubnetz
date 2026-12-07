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
        if (!ClubModules.IsKnown(module))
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

    public bool IsActiveOn(DateOnly day) => ValidFrom <= day && (ValidUntil is null || day <= ValidUntil);

    /// <summary>Not over on that day: active or starting later.</summary>
    public bool IsCurrentOrUpcoming(DateOnly day) => ValidUntil is null || (day <= ValidUntil && ValidFrom <= ValidUntil);

    /// <summary>Ends the grant on <paramref name="lastDay"/> (a grant that starts later ends before it starts). Never extends it.</summary>
    public void End(DateOnly lastDay)
    {
        if (ValidUntil is { } until && until <= lastDay)
            return;
        ValidUntil = lastDay < ValidFrom ? ValidFrom.AddDays(-1) : lastDay;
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
    /// <summary>The modules the grants give on <paramref name="day"/>.</summary>
    public static List<ClubModule> ActiveModules(IEnumerable<ClubModuleGrant> grants, DateOnly day)
        => ClubModules.Normalize(grants.Where(g => g.IsActiveOn(day)).Select(g => g.Module));
}

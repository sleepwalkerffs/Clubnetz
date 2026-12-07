using System.Runtime.InteropServices;
using Bookennis.Domain.Base;

namespace Bookennis.Domain.Billing;

/// <summary>
/// How many courts and registered members a club had on a day (one row per club and day, written by the nightly billing job).
/// The renewal in January charges the most members of the year before, so members who register after New Year are paid for too.
/// Registered = club members enrolled in the season that is running that day.
/// </summary>
[Guid("4F8B2E61-9A3D-4C5E-B7F1-0D6A2C8E3B95")]
public class ClubUsageSnapshot : TenantDomainEntity
{
#pragma warning disable CS8618
    private ClubUsageSnapshot() { }
#pragma warning restore CS8618

    public ClubUsageSnapshot(int clubId, DateOnly day, int courts, int registeredMembers)
    {
        ClubId = clubId;
        Day = day;
        Courts = courts;
        RegisteredMembers = registeredMembers;
    }

    public DateOnly Day { get; private set; }
    public int Courts { get; private set; }
    public int RegisteredMembers { get; private set; }

    public void Update(int courts, int registeredMembers)
    {
        Courts = courts;
        RegisteredMembers = registeredMembers;
    }
}

using System.Drawing;
using System.Runtime.InteropServices;
using Bookennis.Domain.Base;
using Bookennis.Domain.Members;

namespace Bookennis.Domain.Clubs;

[Guid("2355BF70-9389-4FEB-AE70-4816DCE007C0")]
public class PlayMode : TenantDomainEntity
{
#pragma warning disable CS8618 // Non-nullable field must contain a non-null value when exiting constructor. Consider declaring as nullable.
    private PlayMode() { }
#pragma warning restore CS8618 // Non-nullable field must contain a non-null value when exiting constructor. Consider declaring as nullable.

    internal PlayMode(Club club, MemberRole[] allowedRoles, Color color, int? fixedPlayerCount, bool isChargingBookingSubscription, string name, TimeSpan? fixedDuration, bool canOverbook, bool commentAllowed, int? maxBookingsPerSeason = null, bool allowRecurring = false, bool? countsInStatistics = null, bool? countsForRanking = null)
    {
        Club = club;
        ClubId = club.Id;
        AllowedRoles = allowedRoles;
        Color = color;
        FixedPlayerCount = fixedPlayerCount;
        IsChargingBookingSubscription = isChargingBookingSubscription;
        Name = name;
        FixedDuration = fixedDuration;
        CanOverbook = canOverbook;
        CommentAllowed = commentAllowed;
        MaxBookingsPerSeason = maxBookingsPerSeason;
        AllowRecurring = allowRecurring;
        SetCounting(isChargingBookingSubscription, countsInStatistics, countsForRanking);
    }
    public Club Club { get; private set; }
    public MemberRole[] AllowedRoles { get; private set; }
    public bool CanOverbook { get; private set; }
    public Color Color { get; private set; }
    public int? FixedPlayerCount { get; private set; }
    /// <summary>
    /// Counts toward the booking limits of the members: bookings per week, one booking in advance per day and no second booking
    /// at the same time. Says nothing about statistics (<see cref="CountsInStatistics"/>).
    /// </summary>
    public bool IsChargingBookingSubscription { get; private set; }

    /// <summary>A match in the statistics of the members and the club, the booking history and the Wrapped.</summary>
    public bool CountsInStatistics { get; private set; }

    /// <summary>Counts for the leaderboard and the tier badges. Only a play mode that counts in the statistics can count here.</summary>
    public bool CountsForRanking { get; private set; }
    public string Name { get; private set; }
    public TimeSpan? FixedDuration { get; private set; }
    public bool CommentAllowed { get; private set; }
    public int? MaxBookingsPerSeason { get; private set; }
    public bool AllowRecurring { get; private set; }

    /// <summary>
    /// The courts the play mode can be booked on. Empty: every court of the club (the default).
    /// Bookings that already exist on other courts are kept when the list changes.
    /// </summary>
    public int[] CourtIds { get; private set; } = [];

    public bool IsAllowedOnCourt(int courtId) => CourtIds.Length == 0 || CourtIds.Contains(courtId);

    /// <summary>Limits the play mode to these courts; an empty list allows every court.</summary>
    public void RestrictToCourts(IEnumerable<int> courtIds) => CourtIds = courtIds.Distinct().Order().ToArray();

    public void Update(MemberRole[] allowedRoles, Color color, int? fixedPlayerCount, bool isChargingBookingSubscription, string name, TimeSpan? fixedDuration, bool canOverbook, bool commentAllowed, int? maxBookingsPerSeason = null, bool allowRecurring = false, bool? countsInStatistics = null, bool? countsForRanking = null)
    {
        AllowedRoles = allowedRoles;
        Color = color;
        FixedPlayerCount = fixedPlayerCount;
        IsChargingBookingSubscription = isChargingBookingSubscription;
        Name = name;
        FixedDuration = fixedDuration;
        CanOverbook = canOverbook;
        CommentAllowed = commentAllowed;
        MaxBookingsPerSeason = maxBookingsPerSeason;
        AllowRecurring = allowRecurring;
        UpdateCounting(countsInStatistics, countsForRanking);
    }

    /// <summary>
    /// A new play mode without the statistics flags (an older client) counts everywhere exactly when it counts toward the
    /// booking limits, as before the flags were split.
    /// </summary>
    private void SetCounting(bool isChargingBookingSubscription, bool? countsInStatistics, bool? countsForRanking)
    {
        CountsInStatistics = countsInStatistics ?? isChargingBookingSubscription;
        CountsForRanking = CountsInStatistics && (countsForRanking ?? isChargingBookingSubscription);
    }

    /// <summary>A change that doesn't send the flags (an older client or integration) keeps them as they are.</summary>
    private void UpdateCounting(bool? countsInStatistics, bool? countsForRanking)
    {
        CountsInStatistics = countsInStatistics ?? CountsInStatistics;
        CountsForRanking = CountsInStatistics && (countsForRanking ?? CountsForRanking);
    }
}

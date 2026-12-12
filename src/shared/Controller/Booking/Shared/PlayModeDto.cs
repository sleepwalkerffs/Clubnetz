using Bookennis.Shared.Controller.Shared;

namespace Bookennis.Shared.Controller.Booking.Shared;

public record PlayModeDto
{
    public required int Id { get; init; }
    public required List<MemberRole> AllowedRoles { get; init; }
    public required int Color { get; init; }
    public required int? FixedPlayerCount { get; init; }
    public required bool IsChargingBookingSubscription { get; init; }
    public required string Name { get; init; }
    public required TimeSpan? FixedDuration { get; init; }
    public required bool CanOverbook { get; init; }
    public required bool CommentAllowed { get; init; }
    public required int? MaxBookingsPerSeason { get; init; }
    public required bool AllowRecurring { get; init; }

    /// <summary>A match in the statistics, booking history and Wrapped (<see cref="IsChargingBookingSubscription"/> is only the booking limits).</summary>
    public bool CountsInStatistics { get; init; }

    /// <summary>Counts for the leaderboard and the tier badges.</summary>
    public bool CountsForRanking { get; init; }

    /// <summary>The courts the play mode can be booked on; empty means every court.</summary>
    public List<int> CourtIds { get; init; } = [];

    public bool IsAllowedOnCourt(int courtId) => CourtIds.Count == 0 || CourtIds.Contains(courtId);
}

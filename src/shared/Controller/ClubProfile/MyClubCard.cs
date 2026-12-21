namespace Bookennis.Shared.Controller.ClubProfile;

/// <summary>A card of "My club" a member can pin (the same numbers as in the domain).</summary>
public enum MyClubCard
{
    UpcomingMatches = 0,
    News = 1,
    Events = 2,
    BadgeProgress = 3,
    Season = 4,
    BookingLimits = 5,
    Account = 6,
    Family = 7,
    BookingHistory = 8,
}

public record UpdatePinnedCardsModel
{
    /// <summary>All pinned cards, in the order they are shown.</summary>
    public List<MyClubCard> Cards { get; init; } = [];
}

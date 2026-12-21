namespace Bookennis.Domain.Members;

/// <summary>A card of "My club" a member can pin. The numbers are stored: never change them.</summary>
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

/// <summary>How a member arranged "My club": the pinned cards, which come first on every device.</summary>
public class MemberStartPageSettings
{
    private MemberStartPageSettings() { }

    public MemberStartPageSettings(int memberId) => MemberId = memberId;

    public int MemberId { get; private set; }

    /// <summary>In the order they are shown.</summary>
    public MyClubCard[] PinnedCards { get; private set; } = [];

    /// <summary>Unknown cards and repeated ones are left out.</summary>
    public void PinCards(IEnumerable<MyClubCard> cards) => PinnedCards = cards.Where(Enum.IsDefined).Distinct().ToArray();
}

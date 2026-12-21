using Bookennis.Shared.Controller.Shared;

namespace Bookennis.Shared.Controller.ClubProfile;

public record GetClubProfileResult
{
    public required string ClubName { get; set; }
    public required int MemberId { get; set; }

    /// <summary>The club's own logo, <c>null</c> when it has none (the app shows the initials).</summary>
    public string? LogoUrl { get; set; }

    public required MemberRole[] Role { get; set; }

    /// <summary>
    /// An application administrator who is not a member of the club: <see cref="MemberId"/> is 0 and everything that
    /// belongs to a member (own bookings, statistics, registrations) is not available.
    /// </summary>
    public bool IsSupportMode { get; set; }

    /// <summary>IANA id of the club's time zone: the app shows every time in it, whatever the device's time zone.</summary>
    public string TimeZoneId { get; set; } = "Europe/Vienna";

    /// <summary>The country of the club: how dates, times and amounts are written.</summary>
    public Country Country { get; set; }

    /// <summary>ISO 4217 code in lower case, e.g. "eur" or "usd".</summary>
    public string Currency { get; set; } = "eur";

    /// <summary>What the club is about: the app takes its words (courts or tables) and icons from it.</summary>
    public Sport MainSport { get; set; }

    /// <summary>
    /// The club's basis is active today. Without it the club is locked: members see that the club is not active, its admins only reach the
    /// billing and the courts (the server answers everything else with <c>ClubBasisNotIncluded</c>); support mode sees everything.
    /// </summary>
    public bool HasBasis { get; set; } = true;

    /// <summary>A platform administrator deactivated the club: everybody but support mode only sees that (the server refuses the rest).</summary>
    public bool IsDeactivated { get; set; }

    /// <summary>The modules the club has today; the FE hides the pages of the others (the server refuses them anyway).</summary>
    public List<Bookennis.Shared.Controller.Billing.ClubModule> Modules { get; set; } = [];


    /// <summary>
    /// The member may see the other members: enrolled in the active season, a parent of an enrolled child, a staff role (anything but
    /// User), or support mode. Members who are not active see the booking calendar anonymized and have no leaderboard,
    /// statistics, season review, subscription planner or profiles and trophy cases of others; they can buy court time.
    /// </summary>
    public bool IsActiveMember { get; set; }

    /// <summary>The member or a child of their family is in a team of the active season: the menu shows "My teams".</summary>
    public bool IsInTeam { get; set; }

    /// <summary>The club has teams in the active season: the menu shows the match overview.</summary>
    public bool HasTeams { get; set; }

    /// <summary>
    /// What the member may do in the club (role matrix and grants without a resource; Admin and support mode have everything). The app uses it to show
    /// or hide things, the server decides.
    /// </summary>
    public List<Bookennis.Shared.Controller.Permissions.Permission> Permissions { get; set; } = [];

    /// <summary>
    /// Permissions of <see cref="Permissions"/> that hold only for some courts or play modes, or not for some (grants limited to a resource).
    /// A permission that is not listed holds for every resource.
    /// </summary>
    public List<Bookennis.Shared.Controller.Permissions.PermissionScopeDto> PermissionScopes { get; set; } = [];

    /// <summary>The cards the member pinned on "My club", in the order they are shown. Empty in support mode.</summary>
    public List<MyClubCard> PinnedCards { get; set; } = [];
}


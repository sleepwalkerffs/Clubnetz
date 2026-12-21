using Bookennis.Shared.Controller.Shared;

namespace Bookennis.Client.Services.Store.Profile.Models;

public record ClubProfileModel
{
    public required string ClubName { get; set; }
    public required int ClubId { get; init; }
    public required int MemberId { get; init; }
    public required MemberRole[] MemberRole { get; init; }

    /// <summary>An application administrator who opened a club they are not a member of: <see cref="MemberId"/> is 0.</summary>
    public bool IsSupportMode { get; init; }

    /// <summary>See <c>GetClubProfileResult.IsActiveMember</c>: enrolled in the active season, parent of an enrolled child, staff or support mode.</summary>
    public bool IsActiveMember { get; init; }

    /// <summary>See <c>GetClubProfileResult.IsInTeam</c>.</summary>
    public bool IsInTeam { get; init; }

    /// <summary>See <c>GetClubProfileResult.HasTeams</c>.</summary>
    public bool HasTeams { get; init; }

    /// <summary>IANA id of the club's time zone: the app runs on it (see <c>ClubRegion</c>).</summary>
    public string TimeZoneId { get; init; } = "Europe/Vienna";

    /// <summary>The club's country: how dates, times and amounts are written.</summary>
    public Country Country { get; init; }

    /// <summary>ISO 4217 code in lower case, e.g. "eur" or "usd".</summary>
    public string Currency { get; init; } = "eur";

    /// <summary>What the club is about: the app takes its words (courts or tables) and icons from it (see <c>ClubSport</c>).</summary>
    public Sport MainSport { get; init; }

    /// <summary>See <c>GetClubProfileResult.Permissions</c>: what the member may do in the club. A convenience for the UI, the server decides.</summary>
    public List<Bookennis.Shared.Controller.Permissions.Permission> Permissions { get; init; } = [];

    /// <summary>See <c>GetClubProfileResult.PermissionScopes</c>: permissions that hold only for some courts or play modes, or not for some.</summary>
    public List<Bookennis.Shared.Controller.Permissions.PermissionScopeDto> PermissionScopes { get; init; } = [];

    /// <summary>See <c>GetClubProfileResult.Modules</c>: the modules the club has today. The pages of the others are hidden (the server refuses them).</summary>
    public List<Bookennis.Shared.Controller.Billing.ClubModule> Modules { get; init; } = [];

    /// <summary>The club has the basis today; without it the club is locked (see <c>IClubProfileStore.IsClubLocked</c>).</summary>
    public bool HasBasis { get; init; } = true;

    /// <summary>A platform administrator deactivated the club (see <c>IClubProfileStore.IsClubDeactivated</c>).</summary>
    public bool IsDeactivated { get; init; }

    /// <summary>The club's own logo, <c>null</c> when it has none (the initials are shown).</summary>
    public string? LogoUrl { get; set; }

    /// <summary>The cards pinned on "My club", in the order they are shown.</summary>
    public List<Bookennis.Shared.Controller.ClubProfile.MyClubCard> PinnedCards { get; set; } = [];
}
using Bookennis.Client.Services.HttpClients;
using Bookennis.Client.Services.Store.Base;
using Bookennis.Client.Services.Store.Profile.Models;
using Bookennis.Shared.Controller.ClubProfile;
using Bookennis.Shared.Controller.Shared;

namespace Bookennis.Client.Services.Store.ClubProfile;

public interface IClubProfileStore : ISemaphoreStore
{
    event Action OnClubProfileChanged;
    event Action OnBookingOptionsChanged;

    /// <summary>The logo or the pinned cards of the open club changed. Nothing has to be loaded again (unlike <see cref="OnClubProfileChanged"/>).</summary>
    event Action OnAppearanceChanged;
    bool IsClubProfileLoaded { get; }
    int SelectedClubId { get; }
    int MemberId { get; }
    MemberRole[] Roles { get; }
    ClubProfileModel? SelectedClub { get; }

    /// <summary>
    /// An application administrator looks after a club without being a member of it: there is no member
    /// (<see cref="MemberId"/> is 0), so everything personal (My Club, own bookings, statistics) is not available.
    /// </summary>
    bool IsSupportMode { get; }

    /// <summary>
    /// The member may see the other members (enrolled in the active season, parent of an enrolled child, staff, or support mode). Members who are not
    /// active see the booking calendar anonymized, buy court time and have no leaderboard, statistics, season review, subscription planner or
    /// profiles of others: the backend answers those with 403.
    /// </summary>
    bool IsActiveMember { get; }

    /// <summary>The member or a child of their family is in a team of the active season ("My teams" in the menu).</summary>
    bool IsInTeam { get; }

    /// <summary>The club has teams in the active season (the match overview in the menu).</summary>
    bool HasTeams { get; }

    /// <summary>
    /// Whether the member has the permission in the club (role matrix and grants, Admin and support mode have all). Use it instead of
    /// checking roles: the club admin decides what a role may do. A convenience only, the server decides.
    /// </summary>
    bool HasPermission(Bookennis.Shared.Controller.Permissions.Permission permission);

    /// <summary>Whether the member has the permission for this court or play mode (grants can limit it to single ones). The server decides.</summary>
    bool HasPermission(Bookennis.Shared.Controller.Permissions.Permission permission, Bookennis.Shared.Controller.Permissions.PermissionResourceType resourceType, int resourceId);
    /// <summary>
    /// Whether the club has the module today (booked, granted or legacy, see <c>GetClubProfileResult.Modules</c>). Pages, links and cards of a
    /// module the club doesn't have are hidden and their data isn't loaded: the server refuses them with <c>ClubModuleNotIncluded</c>.
    /// </summary>
    bool HasModule(Bookennis.Shared.Controller.Billing.ClubModule module);

    /// <summary>The club has the basis today (bought, granted, trial or legacy). Without it the club is locked, see <see cref="IsClubLocked"/>.</summary>
    bool HasBasis { get; }

    /// <summary>
    /// The club has no basis and this is not support mode: members see "club not active", club admins only reach Billing and the club
    /// settings (courts). The server answers everything else with 412 <c>ClubBasisNotIncluded</c>. Navigation shows only those links.
    /// </summary>
    bool IsClubLocked { get; }

    /// <summary>
    /// A platform administrator deactivated the club: it is locked for everybody, its admins too (no billing, no settings). Support mode
    /// sees everything.
    /// </summary>
    bool IsClubDeactivated { get; }

    GetBookingOptionsResult? BookingOptions { get; }
    Task LoadClubProfile(int clubId);
    Task LoadBookingOptions();

    /// <summary>The cards pinned on "My club", in the order they are shown.</summary>
    IReadOnlyList<MyClubCard> PinnedCards { get; }

    /// <summary>Pins a card (after the others) or unpins it. Shown at once, and taken back when saving fails.</summary>
    Task<HttpResult> TogglePinnedCard(MyClubCard card);

    Task<HttpResult> UploadLogo(Stream imageStream, string fileName, string contentType);
    Task<HttpResult> DeleteLogo();
}
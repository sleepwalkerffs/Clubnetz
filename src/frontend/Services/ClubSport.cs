using Bookennis.Shared.Controller.Shared;

namespace Bookennis.Client.Services;

/// <summary>
/// The main sport of the open club: the app takes its words (courts or tables, see <see cref="Localization.ClubTermStringLocalizerFactory"/>)
/// and icons (<see cref="Utils.SportExtensions.Icon"/>) from it. Set by <c>ClubWithStoreLayout</c> before anything of the club renders, on every
/// club page; pages outside a club <see cref="Reset"/> it (admin, login and error layouts): those speak of courts.
/// </summary>
public static class ClubSport
{
    public static Sport MainSport { get; private set; } = Sport.Tennis;

    /// <summary>What the club calls the things members book.</summary>
    public static CourtTerm Term => MainSport.Term();

    /// <summary>Pages outside a club (admin, login, errors) speak of courts: the last club's words would be wrong for every other club.</summary>
    public static void Reset() => Apply(Sport.Tennis);

    public static void Apply(Sport mainSport) => MainSport = mainSport;
}

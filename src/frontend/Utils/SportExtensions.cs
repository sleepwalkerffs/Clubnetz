using Bookennis.Client.Localization;
using Bookennis.Client.Services;
using Bookennis.Shared.Controller.Club;
using Bookennis.Shared.Controller.Shared;
using Microsoft.Extensions.Localization;
using MudBlazor;

namespace Bookennis.Client.Utils;

/// <summary>
/// Sports of courts, enrollments and membership plans. Lists of sports are empty for "every sport".
/// A club whose courts all have the same sport sees nothing of it: check <see cref="HasSeveralSports"/> before showing sport UI.
/// </summary>
public static class SportExtensions
{
    /// <summary>Every sport the app knows: what a court can be for.</summary>
    public static readonly Sport[] All = Enum.GetValues<Sport>();

    /// <summary>The club's courts are for more than one sport (tennis and padel): only then the app shows sports.</summary>
    public static bool HasSeveralSports(this IEnumerable<CourtResult> courts) => courts.Select(c => c.Sport).Distinct().Skip(1).Any();

    /// <summary>The sports of the club's courts, ordered: what enrollments and membership plans can be for.</summary>
    public static List<Sport> ClubSports(this IEnumerable<CourtResult> courts) => courts.Select(c => c.Sport).Distinct().Order().ToList();

    /// <summary>The list covers the sport; an empty (or missing) list covers every sport.</summary>
    public static bool Covers(this IReadOnlyCollection<Sport>? sports, Sport sport) => sports is null || sports.Count == 0 || sports.Contains(sport);

    /// <summary>
    /// Emoji of the sport, for chips and labels next to its name. There is no padel emoji: padel shares the paddle of table tennis,
    /// which a club rarely has next to it.
    /// </summary>
    public static string Emoji(this Sport sport) => sport switch
    {
        Sport.Padel => "🏓",
        Sport.Squash => "🟡",
        Sport.Badminton => "🏸",
        Sport.Pickleball => "🥒",
        Sport.TableTennis => "🏓",
        Sport.Billiards => "🎱",
        _ => "🎾",
    };

    /// <summary>The icon of the sport (SVG content of a 24×24 <see cref="MudIcon"/>), see <see cref="SportIcons"/>.</summary>
    public static string Icon(this Sport sport) => sport switch
    {
        Sport.Padel => SportIcons.Padel,
        Sport.Squash => SportIcons.Squash,
        Sport.Badminton => SportIcons.Badminton,
        Sport.Pickleball => SportIcons.Pickleball,
        Sport.TableTennis => SportIcons.TableTennis,
        Sport.Billiards => SportIcons.Billiards,
        _ => Icons.Material.Filled.SportsTennis,
    };

    /// <summary>The icon of the open club's main sport: booking buttons, navigation and stat tiles.</summary>
    public static string ClubIcon => ClubSport.MainSport.Icon();

    /// <summary>A CSS class name part of the sport (<c>"table-tennis"</c>): the decorative backgrounds of the hero banners.</summary>
    public static string CssName(this Sport sport) => sport switch
    {
        Sport.TableTennis => "table-tennis",
        _ => sport.ToString().ToLowerInvariant(),
    };

    public static string Name(this Sport sport, IStringLocalizer<SharedLocale> locale) => locale[$"Sport_{sport}"];

    /// <summary>"🎾 Tennis"</summary>
    public static string Label(this Sport sport, IStringLocalizer<SharedLocale> locale) => $"{sport.Emoji()} {sport.Name(locale)}";

    /// <summary>"Tennis, Padel", or "Every sport" for an empty list.</summary>
    public static string Names(this IReadOnlyCollection<Sport>? sports, IStringLocalizer<SharedLocale> locale)
        => sports is null || sports.Count == 0 || All.All(sports.Contains)
            ? locale["Sports_Every"]
            : string.Join(", ", sports.Distinct().Order().Select(s => s.Name(locale)));

    /// <summary>
    /// The sports for saving: ordered, and empty ("every sport") when every sport that was offered is ticked, which means the same:
    /// a tennis and padel club that ticks both keeps every sport, also one it adds later.
    /// </summary>
    public static List<Sport> Normalize(this IEnumerable<Sport> sports, IReadOnlyCollection<Sport> offered)
    {
        var list = sports.Distinct().Order().ToList();
        return list.Count > 0 && offered.All(list.Contains) ? [] : list;
    }
}

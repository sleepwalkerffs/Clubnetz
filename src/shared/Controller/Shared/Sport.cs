namespace Bookennis.Shared.Controller.Shared;

/// <summary>The sport of a court; a copy of <c>Bookennis.Domain.Courts.Sport</c> (same values).</summary>
public enum Sport
{
    Tennis = 0,
    Padel = 1,
    Squash = 2,
    Badminton = 3,
    Pickleball = 4,
    TableTennis = 5,
    Billiards = 6,
}

/// <summary>What a club calls the things members book: the wording of the app follows the main sport of the club (see <see cref="SportFacts.Term"/>).</summary>
public enum CourtTerm
{
    Court = 0,
    Table = 1,
}

/// <summary>What follows from a sport; the domain has the same rules for its copy of the enum (<c>Sports.IsIndoorSport</c>).</summary>
public static class SportFacts
{
    /// <summary>What the courts of the sport are called: tables for table tennis and billiards, courts for the rest.</summary>
    public static CourtTerm Term(this Sport sport) => sport is Sport.TableTennis or Sport.Billiards ? CourtTerm.Table : CourtTerm.Court;

    /// <summary>The sport is played indoors: new courts of it start as indoor courts (no weather forecast).</summary>
    public static bool IsIndoorSport(this Sport sport) => sport is not (Sport.Tennis or Sport.Padel or Sport.Pickleball);

    /// <summary>
    /// The suffix of the texts written for a term (<c>"BookCourt@Table"</c> next to <c>"BookCourt"</c>); <c>null</c> for courts,
    /// whose texts are the plain keys.
    /// </summary>
    public static string? KeySuffix(this CourtTerm term) => term == CourtTerm.Court ? null : "@" + term;
}

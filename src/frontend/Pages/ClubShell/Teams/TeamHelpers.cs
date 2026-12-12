using Bookennis.Shared.Controller.Shared;
using Bookennis.Shared.Controller.Teams;

namespace Bookennis.Client.Pages.ClubShell.Teams;

/// <summary>Age groups as tennis counts them: the age a player reaches in the year of the season.</summary>
public enum AgeGroup
{
    All,
    U10,
    U12,
    U15,
    U18,
    Adults,
    Over35,
    Over45,
    Over55,
    Over65,
}

public enum GenderFilter
{
    All,
    Women,
    Men,
}

public static class TeamHelpers
{
    public static int AgeIn(int year, TeamCandidateDto candidate) => year - candidate.BirthYear;

    public static bool Matches(AgeGroup group, int age) => group switch
    {
        AgeGroup.U10 => age < 10,
        AgeGroup.U12 => age < 12,
        AgeGroup.U15 => age < 15,
        AgeGroup.U18 => age < 18,
        AgeGroup.Adults => age >= 18,
        AgeGroup.Over35 => age >= 35,
        AgeGroup.Over45 => age >= 45,
        AgeGroup.Over55 => age >= 55,
        AgeGroup.Over65 => age >= 65,
        _ => true,
    };

    public static bool Matches(GenderFilter filter, Gender gender) => filter switch
    {
        GenderFilter.Women => gender == Gender.Female,
        GenderFilter.Men => gender == Gender.Male,
        _ => true,
    };

    /// <summary>Filters the pool: age group (in the year of the season), gender, sport and a search over first and last name.</summary>
    public static IEnumerable<TeamCandidateDto> Filter(IEnumerable<TeamCandidateDto> candidates, int year, AgeGroup age, GenderFilter gender, Sport? sport, string? search)
    {
        var terms = (search ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        return candidates.Where(c =>
            Matches(age, AgeIn(year, c))
            && Matches(gender, c.Gender)
            && (sport is null || c.Sports.Count == 0 || c.Sports.Contains(sport.Value))
            && terms.All(term => c.FirstName.Contains(term, StringComparison.CurrentCultureIgnoreCase) || c.LastName.Contains(term, StringComparison.CurrentCultureIgnoreCase)));
    }

    public static string Name(TeamCandidateDto candidate) => $"{candidate.FirstName} {candidate.LastName}";

    /// <summary>"4 h" or "1.5 h" per week.</summary>
    public static string Hours(int minutes) => (minutes / 60.0).ToString(minutes % 60 == 0 ? "0" : "0.#", System.Globalization.CultureInfo.CurrentCulture);
}

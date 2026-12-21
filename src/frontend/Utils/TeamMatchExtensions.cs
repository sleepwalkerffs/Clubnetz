using System.Globalization;
using Bookennis.Shared.Controller.Teams;

namespace Bookennis.Client.Utils;

public static class TeamMatchExtensions
{
    /// <summary>The court's short name, as the planner shows it ("C. EK"); its name when it has none.</summary>
    public static string ShortName(this TeamMatchCourtDto court)
        => string.IsNullOrWhiteSpace(court.Alias) ? court.Name : court.Alias;

    /// <summary>
    /// The courts of a home match grouped by their time, earliest first. One group without a time when they are all booked for the match time.
    /// </summary>
    public static List<(List<TeamMatchCourtDto> Courts, string? Time)> CourtGroups(this TeamMatchDto match)
    {
        if (match.Courts.All(c => c.From == match.StartsAt && c.To == match.EndsAt))
            return [(match.Courts, null)];

        return match.Courts
            .GroupBy(c => (c.From, c.To))
            .OrderBy(g => g.Key.From).ThenBy(g => g.Key.To)
            .Select(g => (g.ToList(), (string?)$"{Time(g.Key.From)}–{Time(g.Key.To)}"))
            .ToList();
    }

    /// <summary>
    /// The courts of a home match as text, with their short names: "1, 2" when they are all booked for the match time, otherwise grouped by their
    /// time ("3, C. EK 10:00–12:00 · 5, 6 10:00–15:30").
    /// </summary>
    public static string CourtsText(this TeamMatchDto match)
        => string.Join(" · ", match.CourtGroups().Select(g => string.Join(", ", g.Courts.Select(c => c.ShortName())) + (g.Time is null ? "" : $" {g.Time}")));

    private static string Time(DateTimeOffset value) => value.ToLocalTime().ToString("t", CultureInfo.CurrentCulture);
}

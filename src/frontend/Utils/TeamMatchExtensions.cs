using System.Globalization;
using Bookennis.Shared.Controller.Teams;

namespace Bookennis.Client.Utils;

public static class TeamMatchExtensions
{
    /// <summary>
    /// The courts of a home match: "1, 2" when they are all booked for the match time, otherwise grouped by their time
    /// ("3, 6 16:00–21:00 · 4, 5 18:00–21:00").
    /// </summary>
    public static string CourtsText(this TeamMatchDto match)
    {
        if (match.Courts.All(c => c.From == match.StartsAt && c.To == match.EndsAt))
            return string.Join(", ", match.Courts.Select(c => c.Name));

        return string.Join(" · ", match.Courts
            .GroupBy(c => (c.From, c.To))
            .OrderBy(g => g.Key.From).ThenBy(g => g.Key.To)
            .Select(g => $"{string.Join(", ", g.Select(c => c.Name))} {Time(g.Key.From)}–{Time(g.Key.To)}"));
    }

    private static string Time(DateTimeOffset value) => value.ToLocalTime().ToString("t", CultureInfo.CurrentCulture);
}

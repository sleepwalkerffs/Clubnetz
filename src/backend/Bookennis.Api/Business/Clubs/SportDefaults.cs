using System.Drawing;
using Bookennis.Domain.Clubs;
using Bookennis.Domain.Courts;
using Bookennis.Domain.Members;
using Bookennis.Domain.User;

namespace Bookennis.Api.Business.Clubs;

/// <summary>What a new club of a sport starts with. The club admin changes all of it afterwards.</summary>
public static class SportDefaults
{
    /// <summary>The play modes of a new club: named in German, except for clubs in the United States.</summary>
    public static List<Club.PlayModeDto> PlayModes(Sport sport, Country country)
    {
        var german = country != Country.UnitedStates;
        var singles = german ? "Einzel" : "Singles";
        var doubles = german ? "Doppel" : "Doubles";

        return sport switch
        {
            Sport.Padel => [Mode("Padel", Color.SeaGreen, 4, TimeSpan.FromMinutes(90))],
            Sport.Squash => [Mode(singles, Color.SeaGreen, 2, TimeSpan.FromHours(1))],
            Sport.Pickleball => [Mode(doubles, Color.SeaGreen, 4, TimeSpan.FromHours(1)), Mode(singles, Color.SteelBlue, 2, TimeSpan.FromHours(1))],
            // A pool table takes one to four players; snooker frames take longer
            Sport.Billiards => [Mode("Pool", Color.SeaGreen, null, TimeSpan.FromHours(1)), Mode("Snooker", Color.SteelBlue, null, TimeSpan.FromHours(2))],
            // Tennis, badminton and table tennis
            _ => [Mode(singles, Color.SeaGreen, 2, TimeSpan.FromHours(1)), Mode(doubles, Color.SteelBlue, 4, TimeSpan.FromHours(1))],
        };
    }

    private static Club.PlayModeDto Mode(string name, Color color, int? players, TimeSpan duration)
        => new([MemberRole.User], color, players, false, name, duration, false, false);
}

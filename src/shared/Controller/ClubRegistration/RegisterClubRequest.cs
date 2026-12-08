using Bookennis.Global.Intervals;
using Bookennis.Shared.Controller.Shared;

namespace Bookennis.Shared.Controller.ClubRegistration;

/// <summary>A signed-in user registers a new club and becomes its first admin (<c>POST api/ClubRegistration</c>).</summary>
public record RegisterClubRequest
{
    public required string Name { get; init; }
    public Sport MainSport { get; init; }
    public Country Country { get; init; }
    public required string TimeZoneId { get; init; }
    public required string Currency { get; init; }
    public required TimeOnlyInterval OpeningHours { get; init; }
    public required TimeOnlyInterval PrimeTimeHours { get; init; }

    /// <summary>How many courts (or tables) of the main sport the club gets; their names can be changed later.</summary>
    public int CourtCount { get; init; }

    /// <summary>The first season of the club.</summary>
    public DateOnly SeasonStart { get; init; }
    public DateOnly SeasonEnd { get; init; }

    /// <summary>About how many members the club has (only for the platform, not stored).</summary>
    public int? MemberCount { get; init; }

    /// <summary>How the club books its courts today (only for the platform, not stored).</summary>
    public string? CurrentSystem { get; init; }

    /// <summary>A phone number to reach the person who registers (only for the platform, not stored).</summary>
    public string? ContactPhone { get; init; }
}

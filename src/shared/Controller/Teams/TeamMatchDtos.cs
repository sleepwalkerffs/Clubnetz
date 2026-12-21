namespace Bookennis.Shared.Controller.Teams;

/// <summary>A championship match of a team. A home match books its courts from <see cref="StartsAt"/> to <see cref="EndsAt"/>.</summary>
public record TeamMatchDto
{
    public required int Id { get; init; }
    public required int TeamId { get; init; }
    public required string TeamName { get; init; }
    public required bool IsYouth { get; init; }
    public required string Opponent { get; init; }
    public required bool IsHome { get; init; }
    public required DateTimeOffset StartsAt { get; init; }

    /// <summary>The planned end; for an away match only when it was entered.</summary>
    public DateTimeOffset? EndsAt { get; init; }

    /// <summary>The courts of a home match (the booking of each); empty for an away match.</summary>
    public required List<TeamMatchCourtDto> Courts { get; init; }

    public int? PlayModeId { get; init; }
    public required int LineupSize { get; init; }
    public string? Round { get; init; }
    public string? Location { get; init; }
    public string? Comment { get; init; }

    /// <summary>The caller may change or cancel the match (a manager of the team).</summary>
    public required bool CanManage { get; init; }

    /// <summary>The caller leads the team on the day: the captain or a manager picks the lineup and says "we're done".</summary>
    public bool CanLead { get; init; }

    /// <summary>The answers of the caller and the children of their family in the team ("can I play?").</summary>
    public List<TeamMatchAnswerDto> MyAnswers { get; init; } = [];

    /// <summary>The members of the caller's family in the team who can answer (self, children).</summary>
    public List<int> OwnMemberIds { get; init; } = [];

    /// <summary>How many members answered yes, maybe and no (for the captain and the managers).</summary>
    public TeamMatchAnswerCountsDto? AnswerCounts { get; init; }

    /// <summary>The lineup: published, or not yet published for the captain and the managers. Empty for members who are not active (no names).</summary>
    public List<TeamMatchLineupPlayerDto> Lineup { get; init; } = [];

    /// <summary>When the lineup was published; <c>null</c>: the team doesn't see it yet.</summary>
    public DateTimeOffset? LineupPublishedAt { get; init; }
}

public enum TeamMatchAnswer
{
    Yes = 0,
    No = 1,
    Maybe = 2,
}

/// <param name="MemberId">The member who answered.</param>
/// <param name="Answer">Can they play?</param>
public record TeamMatchAnswerDto(int MemberId, TeamMatchAnswer Answer);

/// <param name="Yes">Can play.</param>
/// <param name="Maybe">Maybe.</param>
/// <param name="No">Can't play.</param>
/// <param name="Open">Members of the team who did not answer.</param>
public record TeamMatchAnswerCountsDto(int Yes, int Maybe, int No, int Open);

/// <param name="MemberId">The player.</param>
/// <param name="Name">The player's name.</param>
/// <param name="IsSubstitute">A substitute, not one of the players.</param>
/// <param name="CourtName">The court the player is on (home matches).</param>
public record TeamMatchLineupPlayerDto(int MemberId, string Name, bool IsSubstitute, string? CourtName = null);

/// <summary>"Can you play?" for one member (self or a child); <c>null</c> takes the answer back.</summary>
public record AnswerTeamMatchModel
{
    public TeamMatchAnswer? Answer { get; init; }
}

/// <summary>What the captain needs to pick the lineup: the roster with the answers.</summary>
public record TeamMatchLineupDto
{
    public required TeamMatchDto Match { get; init; }
    public required List<TeamMatchRosterEntryDto> Roster { get; init; }

    /// <summary>The players in order (member ids).</summary>
    public required List<int> Players { get; init; }
    public required List<int> Substitutes { get; init; }
}

/// <param name="MemberId">The member.</param>
/// <param name="Name">Their name.</param>
/// <param name="InTeam">A member of the team (others joined the lineup from another team).</param>
/// <param name="Answer">What they said; <c>null</c>: no answer yet.</param>
public record TeamMatchRosterEntryDto(int MemberId, string Name, bool InTeam, TeamMatchAnswer? Answer);

public record SetTeamMatchLineupModel
{
    /// <summary>The players in order, at most the lineup size of the match.</summary>
    public required List<int> Players { get; init; }
    public List<int> Substitutes { get; init; } = [];

    /// <summary>Show the lineup to the team and tell them (push).</summary>
    public bool Publish { get; init; }
}

public record EndTeamMatchEarlyModel
{
    /// <summary>The courts that are done; empty: all courts of the match.</summary>
    public List<int> CourtIds { get; init; } = [];
}

/// <param name="CourtId">The court.</param>
/// <param name="Name">Its name.</param>
/// <param name="BookingId">The booking of the court; <c>null</c> when it was deleted (e.g. by the club admin).</param>
/// <param name="From">When the court is booked from: courts of a match may start at different times.</param>
/// <param name="To">Until when the court is booked.</param>
/// <param name="Alias">Its short name, as the planner shows it ("C. EK"); the name when the court has none.</param>
public record TeamMatchCourtDto(int CourtId, string Name, int? BookingId, DateTimeOffset From, DateTimeOffset To, string Alias = "");

/// <param name="CourtId">The court.</param>
/// <param name="From">Its own start.</param>
/// <param name="To">Its own end.</param>
public record TeamMatchCourtTimeModel(int CourtId, DateTimeOffset From, DateTimeOffset To);

/// <summary>What the match dialog needs for a day: the teams the caller plans matches for in the season of that day, play modes and courts.</summary>
public record TeamMatchSetupDto
{
    /// <summary>The season of the day; <c>null</c>: no season, no team can play then.</summary>
    public int? SeasonId { get; init; }

    public required List<TeamMatchTeamDto> Teams { get; init; }
    public required List<TeamPlayModeDto> PlayModes { get; init; }
    public required List<TeamCourtDto> Courts { get; init; }
}

/// <param name="Id">The team.</param>
/// <param name="Name">Its name.</param>
/// <param name="IsYouth">A youth team.</param>
/// <param name="Sport">Its sport: the match dialog offers the courts of that sport.</param>
/// <param name="LastPlayModeId">The play mode of the team's last home match, to start with.</param>
/// <param name="LastLineupSize">The lineup size of the team's last match, to start with.</param>
public record TeamMatchTeamDto(int Id, string Name, bool IsYouth, Bookennis.Shared.Controller.Shared.Sport Sport, int? LastPlayModeId, int? LastLineupSize);

public record SaveTeamMatchModel
{
    public required string Opponent { get; init; }
    public required bool IsHome { get; init; }
    public required DateTimeOffset StartsAt { get; init; }

    /// <summary>Required for a home match: the courts are booked until then.</summary>
    public DateTimeOffset? EndsAt { get; init; }

    public List<int> CourtIds { get; init; } = [];

    /// <summary>Courts with their own time; the others are booked from <see cref="StartsAt"/> to <see cref="EndsAt"/>. Then the match lasts from the first court's start to the last court's end.</summary>
    public List<TeamMatchCourtTimeModel> CourtTimes { get; init; } = [];

    public int? PlayModeId { get; init; }
    public required int LineupSize { get; init; }
    public string? Round { get; init; }
    public string? Location { get; init; }
    public string? Comment { get; init; }

    /// <summary>Only check the courts and list what would be replaced, save nothing.</summary>
    public bool DryRun { get; init; }

    /// <summary>
    /// The bookings the caller saw in the dry run and agreed to delete. The save fails with <c>TeamMatchHasConflictingBookings</c> when the
    /// match would replace any other booking (somebody booked in the meantime).
    /// </summary>
    public List<int> ConfirmedBookingIdsToRemove { get; init; } = [];
}

public record SaveTeamMatchResult
{
    /// <summary>The saved match; <c>null</c> for a dry run.</summary>
    public TeamMatchDto? Match { get; init; }

    /// <summary>Courts that can't be booked, with the reason (an error code of the backend and its arguments).</summary>
    public required List<TeamMatchCourtErrorDto> CourtErrors { get; init; }

    /// <summary>Bookings on the courts at that time that the match deletes (the players are told).</summary>
    public required List<TeamMatchConflictDto> BookingsToRemove { get; init; }
}

/// <param name="CourtId">The court.</param>
/// <param name="CourtName">Its name.</param>
/// <param name="ErrorCode">Why it can't be booked: an error code of the backend.</param>
/// <param name="Details">The arguments of the error text.</param>
public record TeamMatchCourtErrorDto(int CourtId, string CourtName, string ErrorCode, List<string> Details);

/// <param name="BookingId">The booking that would be deleted.</param>
/// <param name="CourtName">Its court.</param>
/// <param name="From">Its start.</param>
/// <param name="To">Its end.</param>
/// <param name="Title">The play mode, or the team for a practice or match of another team.</param>
/// <param name="PlayerNames">Its players.</param>
public record TeamMatchConflictDto(int BookingId, string CourtName, DateTimeOffset From, DateTimeOffset To, string Title, List<string> PlayerNames);

using Bookennis.Shared.Controller.Shared;

namespace Bookennis.Shared.Controller.Teams;

/// <summary>Everything the teams page needs for one season: the teams the caller may see and the members that can be put into teams.</summary>
public record TeamsBoardDto
{
    public required int SeasonId { get; init; }

    /// <summary>The caller manages every team; otherwise only youth teams (<c>YouthTeamsManage</c>).</summary>
    public required bool CanManageAll { get; init; }

    public required List<TeamDto> Teams { get; init; }

    /// <summary>The members enrolled in the season: the pool the teams are made from.</summary>
    public required List<TeamCandidateDto> Candidates { get; init; }

    /// <summary>The club's sports (a club with one sport shows no sport choice).</summary>
    public required List<Sport> Sports { get; init; }

    /// <summary>The play modes a practice can be booked with.</summary>
    public required List<TeamPlayModeDto> PlayModes { get; init; }

    public required List<TeamCourtDto> Courts { get; init; }

    /// <summary>Earlier seasons with teams, to copy from (newest first).</summary>
    public required List<TeamSeasonDto> SeasonsWithTeams { get; init; }
}

public record TeamDto
{
    public required int Id { get; init; }
    public required int SeasonId { get; init; }
    public required string Name { get; init; }
    public required Sport Sport { get; init; }
    public required bool IsYouth { get; init; }
    public required int SortOrder { get; init; }
    public required int? CaptainMemberId { get; init; }
    public required List<int> MemberIds { get; init; }
    public required List<PracticeWindowDto> PracticeWindows { get; init; }

    /// <summary>The caller may change this team.</summary>
    public required bool CanManage { get; init; }
}

public record PracticeWindowDto
{
    public required DateOnly From { get; init; }
    public required DateOnly To { get; init; }
    public required int MinutesPerWeek { get; init; }
    public required int PlayModeId { get; init; }
    public required bool ExcludePrimeTime { get; init; }

    /// <summary>The courts the team may practice on; empty: every court.</summary>
    public List<int> CourtIds { get; init; } = [];
}

public record TeamCandidateDto
{
    public required int MemberId { get; init; }
    public required string FirstName { get; init; }
    public required string LastName { get; init; }
    public required Gender Gender { get; init; }

    /// <summary>Only the year: enough for age groups (U12, U15, 45+), the birthday stays private.</summary>
    public required int BirthYear { get; init; }

    /// <summary>The sports of the enrollment; empty: every sport.</summary>
    public required List<Sport> Sports { get; init; }
}

/// <summary>A play mode the practice time can book with.</summary>
/// <param name="Id">The play mode's id.</param>
/// <param name="Name">The play mode's name.</param>
/// <param name="Color">The play mode's color as ARGB.</param>
/// <param name="CountsInStatistics">Practice booked with it shows up in the players' statistics.</param>
public record TeamPlayModeDto(int Id, string Name, int Color, bool CountsInStatistics);

public record TeamCourtDto(int Id, string Name, Sport Sport);

public record TeamSeasonDto(int Id, DateOnly From, DateOnly To);

public record SaveTeamModel
{
    public required int SeasonId { get; init; }
    public required string Name { get; init; }
    public required Sport Sport { get; init; }
    public required bool IsYouth { get; init; }
}

public record TeamMembersModel
{
    public required List<int> MemberIds { get; init; }
}

public record MoveTeamMemberModel
{
    public required int ToTeamId { get; init; }
}

public record SetTeamCaptainModel
{
    /// <summary><c>null</c>: the team has no captain.</summary>
    public int? MemberId { get; init; }
}

public record SetPracticeWindowsModel
{
    public required List<PracticeWindowDto> Windows { get; init; }
}

public record CopyTeamsModel
{
    public required int SourceSeasonId { get; init; }
    public required int TargetSeasonId { get; init; }
}

public record CopyTeamsResult
{
    public required int TeamsCopied { get; init; }

    /// <summary>Members of the old teams that are not enrolled in the new season (names), so they were left out.</summary>
    public required List<string> MembersSkipped { get; init; }
}

public record ReorderTeamsModel
{
    public required List<int> TeamIds { get; init; }
}

public record DeleteTeamResult
{
    /// <summary>Upcoming practices that were cancelled with the team.</summary>
    public required int PracticesCancelled { get; init; }

    /// <summary>Upcoming matches that were cancelled with the team (their courts are free again).</summary>
    public int MatchesCancelled { get; init; }
}

// ---- Members: my teams and practice ----

/// <summary>The teams of the caller (and of the children of their family) in the active season.</summary>
public record MyTeamDto
{
    public required int Id { get; init; }
    public required string Name { get; init; }
    public required Sport Sport { get; init; }
    public required bool IsYouth { get; init; }
    public required int? CaptainMemberId { get; init; }
    public required List<TeamRosterEntryDto> Roster { get; init; }

    /// <summary>The caller may book practice for the team (captain or team manager).</summary>
    public required bool CanBookPractice { get; init; }

    /// <summary>The members of the caller's family in this team (self, children) who can say "I'm in".</summary>
    public required List<int> OwnMemberIds { get; init; }

    /// <summary>The caller's own member id when they are in the team (not a child): the player of "I practice too".</summary>
    public int? SelfMemberId { get; init; }

    public required List<PracticeWindowDto> PracticeWindows { get; init; }

    /// <summary>The practice time of this calendar week, for the captain. <c>null</c>: no practice window this week.</summary>
    public required PracticeBudgetDto? ThisWeek { get; init; }

    public required List<TeamPracticeDto> UpcomingPractices { get; init; }

    /// <summary>Practices of the last days whose attendance the captain can still correct.</summary>
    public required List<TeamPracticeDto> RecentPractices { get; init; }

    /// <summary>The team's matches that are not over, home and away.</summary>
    public List<TeamMatchDto> UpcomingMatches { get; init; } = [];
}

public record TeamRosterEntryDto(int MemberId, string Name);

public record PracticeBudgetDto(DateOnly WeekStart, int MinutesPerWeek, int MinutesUsed);

/// <summary>One practice: the courts the team uses at the same time (one booking each). A player is on one court only.</summary>
public record TeamPracticeDto
{
    /// <summary>The booking of the first court: answers, attendance and cancelling act on the whole practice.</summary>
    public required int BookingId { get; init; }
    public required List<PracticeCourtDto> Courts { get; init; }
    public required DateTimeOffset From { get; init; }
    public required DateTimeOffset To { get; init; }
    public required List<TeamRosterEntryDto> Players { get; init; }
}

/// <param name="BookingId">The booking of this court.</param>
/// <param name="CourtId">The court.</param>
/// <param name="CourtName">Its name.</param>
/// <param name="PlayerCount">The players on this court.</param>
public record PracticeCourtDto(int BookingId, int CourtId, string CourtName, int PlayerCount);

public record BookTeamPracticeModel
{
    /// <summary>The courts to book at the same time (one booking each, every court counts toward the hours per week).</summary>
    public required List<int> CourtIds { get; init; }
    public required DateTimeOffset From { get; init; }
    public required DateTimeOffset To { get; init; }

    /// <summary>Repeat every week on the same day and time until this local date (inclusive); <c>null</c>: once.</summary>
    public DateOnly? RepeatWeeklyUntil { get; init; }

    /// <summary>The players from the start (usually the captain). Others say "I'm in" later.</summary>
    public List<int> PlayerIds { get; init; } = [];

    /// <summary>Only check the dates, book nothing.</summary>
    public bool DryRun { get; init; }
}

public record BookTeamPracticeResult
{
    public required List<int> BookingIds { get; init; }

    /// <summary>Dates (and courts) that could not be booked, with the reason (an error code of the backend and its arguments).</summary>
    public required List<SkippedPracticeDto> Skipped { get; init; }

    /// <summary>Dates on which at least one court can be booked (dry run) or was booked.</summary>
    public required List<DateOnly> Dates { get; init; }
}

/// <param name="Date">The date that was skipped.</param>
/// <param name="ErrorCode">Why: an error code of the backend.</param>
/// <param name="Details">The arguments of the error text.</param>
/// <param name="Court">The court that was skipped on that date.</param>
public record SkippedPracticeDto(DateOnly Date, string ErrorCode, List<string> Details, string? Court = null);

public record SetPracticePlayersModel
{
    public required List<int> MemberIds { get; init; }
}

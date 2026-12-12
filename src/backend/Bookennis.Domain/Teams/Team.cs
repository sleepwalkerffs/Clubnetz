using Bookennis.Domain.Base;
using Bookennis.Domain.Courts;
using Bookennis.Domain.Exceptions;
using Bookennis.Global;

namespace Bookennis.Domain.Teams;

/// <summary>
/// A team of a club in one season (e.g. "Herren 1", "U15"). Teams are seasonal: the line-up changes from season to season, and
/// "copy from last season" (<see cref="CopyTo"/>) starts the next season from this one.
/// <para>
/// The captain is part of the team, not a role of the member: there is at most one per team, and it is cleared when the captain leaves
/// the team or the team is deleted. A new captain is always picked on purpose (<see cref="SetCaptain"/>).
/// </para>
/// <para>
/// The sports director gives a team practice time (<see cref="PracticeWindows"/>): within a date range the captain may book a number of
/// minutes per calendar week for team practice (<see cref="EnsurePracticeAllowed"/>).
/// </para>
/// </summary>
public class Team : TenantDomainEntity, IAggregateRoot
{
    public const int MaxNameLength = 60;
    public const int MaxMembers = 80;
    public const int MaxPracticeWindows = 10;
    public const int MinutesPerWeekMax = 7 * 24 * 60;

    public enum ErrorCode
    {
        TeamNameRequired = 0,
        TeamNameTooLong = 1,
        TeamTooManyMembers = 2,
        TeamCaptainNotInTeam = 3,
        TeamPracticeWindowInvalid = 4,
        TeamPracticeWindowsOverlap = 5,
        TeamPracticeWindowOutsideSeason = 6,
        TeamPracticeOutsideWindow = 7,
        TeamPracticeCourtNotAllowed = 8,
        TeamPracticeInPrimeTime = 9,
        TeamPracticeBudgetExceeded = 10,
        TeamPracticeSpansDays = 11,
    }

    private readonly List<TeamMember> members = new();
    private readonly List<TeamPracticeWindow> practiceWindows = new();

#pragma warning disable CS8618
    private Team() { }
#pragma warning restore CS8618

    public Team(int clubId, int seasonId, string name, Sport sport, bool isYouth, int sortOrder)
    {
        ClubId = clubId;
        SeasonId = seasonId;
        SortOrder = sortOrder;
        Update(name, sport, isYouth);
    }

    public int SeasonId { get; private set; }
    public string Name { get; private set; } = "";
    public Sport Sport { get; private set; }

    /// <summary>A youth team: the youth sports director manages it (permission <c>YouthTeamsManage</c>) besides the sports director.</summary>
    public bool IsYouth { get; private set; }

    public int SortOrder { get; private set; }

    /// <summary>The captain, always a member of the team. <c>null</c>: the team has no captain (yet).</summary>
    public int? CaptainMemberId { get; private set; }

    public IReadOnlyList<TeamMember> Members => members.AsReadOnly();
    public IReadOnlyList<TeamPracticeWindow> PracticeWindows => practiceWindows.AsReadOnly();

    public bool HasMember(int memberId) => members.Any(m => m.MemberId == memberId);

    public void Update(string name, Sport sport, bool isYouth)
    {
        var cleaned = name.CleanNullable()
            ?? throw new PreconditionException(ErrorCode.TeamNameRequired, "A team needs a name");

        if (cleaned.Length > MaxNameLength)
            throw new PreconditionException(ErrorCode.TeamNameTooLong, "The name is too long");

        Name = cleaned;
        Sport = sport;
        IsYouth = isYouth;
    }

    public void MoveTo(int sortOrder) => SortOrder = sortOrder;

    /// <summary>Adds the members that are not in the team yet; members already in it are skipped.</summary>
    public void AddMembers(IEnumerable<int> memberIds)
    {
        var added = memberIds.Distinct().Where(id => !HasMember(id)).ToList();
        if (members.Count + added.Count > MaxMembers)
            throw new PreconditionException(ErrorCode.TeamTooManyMembers, [MaxMembers.ToString()], "Too many members in the team");

        members.AddRange(added.Select(id => new TeamMember(this, id)));
    }

    /// <summary>Removes the member. A captain who leaves the team is no longer its captain: the next one is picked on purpose.</summary>
    public void RemoveMember(int memberId)
    {
        members.RemoveAll(m => m.MemberId == memberId);
        if (CaptainMemberId == memberId)
            CaptainMemberId = null;
    }

    /// <summary>Makes a member of the team the captain, or clears the captain with <c>null</c>.</summary>
    public void SetCaptain(int? memberId)
    {
        if (memberId is { } id && !HasMember(id))
            throw new PreconditionException(ErrorCode.TeamCaptainNotInTeam, "The captain must be a member of the team");

        CaptainMemberId = memberId;
    }

    /// <summary>Replaces the practice windows. They must lie in the season (<paramref name="seasonFrom"/>-<paramref name="seasonTo"/>) and not overlap.</summary>
    public void SetPracticeWindows(IReadOnlyCollection<PracticeWindowData> windows, DateOnly seasonFrom, DateOnly seasonTo)
    {
        if (windows.Count > MaxPracticeWindows)
            throw new PreconditionException(ErrorCode.TeamPracticeWindowInvalid, "Too many practice windows");

        foreach (var window in windows)
        {
            if (window.To < window.From || window.MinutesPerWeek <= 0 || window.MinutesPerWeek > MinutesPerWeekMax)
                throw new PreconditionException(ErrorCode.TeamPracticeWindowInvalid, "The practice window is invalid");

            if (window.From < seasonFrom || window.To > seasonTo)
                throw new PreconditionException(ErrorCode.TeamPracticeWindowOutsideSeason, "The practice window must lie in the season");
        }

        var ordered = windows.OrderBy(w => w.From).ToList();
        for (var i = 1; i < ordered.Count; i++)
        {
            if (ordered[i].From <= ordered[i - 1].To)
                throw new PreconditionException(ErrorCode.TeamPracticeWindowsOverlap, "Practice windows must not overlap");
        }

        practiceWindows.Clear();
        practiceWindows.AddRange(ordered.Select(w => new TeamPracticeWindow(this, w)));
    }

    /// <summary>The practice window that contains the local date, if any.</summary>
    public TeamPracticeWindow? PracticeWindowOn(DateOnly localDate)
        => practiceWindows.FirstOrDefault(w => w.From <= localDate && localDate <= w.To);

    /// <summary>
    /// Checks that a practice on <paramref name="localDate"/> may be booked: it lies in a practice window, on one of its courts, outside prime time
    /// when the window says so, and the minutes of the team in that calendar week (<paramref name="minutesUsedInWeek"/>, without this practice)
    /// leave room for it. The normal booking rules (opening hours, blockings, overlaps, ...) are checked by the booking domain service.
    /// </summary>
    /// <returns>The window the practice belongs to.</returns>
    public TeamPracticeWindow EnsurePracticeAllowed(DateOnly localDate, DateOnly localEndDate, int courtId, bool intersectsPrimeTime, int minutes, int minutesUsedInWeek)
    {
        if (localEndDate != localDate)
            throw new PreconditionException(ErrorCode.TeamPracticeSpansDays, "A practice must end on the day it starts");

        var window = PracticeWindowOn(localDate)
            ?? throw new PreconditionException(ErrorCode.TeamPracticeOutsideWindow, "The team has no practice time on this day");

        if (window.CourtIds.Length > 0 && !window.CourtIds.Contains(courtId))
            throw new PreconditionException(ErrorCode.TeamPracticeCourtNotAllowed, "The team can't practice on this court");

        if (window.ExcludePrimeTime && intersectsPrimeTime)
            throw new PreconditionException(ErrorCode.TeamPracticeInPrimeTime, "The team can't practice in prime time");

        var left = Math.Max(0, window.MinutesPerWeek - minutesUsedInWeek);
        if (minutes > left)
            throw new PreconditionException(ErrorCode.TeamPracticeBudgetExceeded, [left.ToString(), window.MinutesPerWeek.ToString()], "The practice time of the week is used up");

        return window;
    }

    /// <summary>
    /// The team for another season ("copy from last season"): name, sport, youth flag and order, the members that are still in the club
    /// (<paramref name="memberIdsToKeep"/>), the captain if they are one of them, and the practice windows moved by <paramref name="shiftDays"/> days
    /// (windows that don't fit the new season are cut to it or left out).
    /// </summary>
    public Team CopyTo(int seasonId, IReadOnlySet<int> memberIdsToKeep, int shiftDays, DateOnly seasonFrom, DateOnly seasonTo)
    {
        var copy = new Team(ClubId, seasonId, Name, Sport, IsYouth, SortOrder);
        copy.AddMembers(members.Select(m => m.MemberId).Where(memberIdsToKeep.Contains));
        if (CaptainMemberId is { } captain && copy.HasMember(captain))
            copy.SetCaptain(captain);

        var windows = practiceWindows
            .Select(w => w.ToData() with { From = w.From.AddDays(shiftDays), To = w.To.AddDays(shiftDays) })
            .Select(w => w with { From = w.From < seasonFrom ? seasonFrom : w.From, To = w.To > seasonTo ? seasonTo : w.To })
            .Where(w => w.From <= w.To)
            .ToList();
        copy.SetPracticeWindows(windows, seasonFrom, seasonTo);
        return copy;
    }
}

public class TeamMember : DomainEntity
{
#pragma warning disable CS8618
    private TeamMember() { }
#pragma warning restore CS8618

    internal TeamMember(Team team, int memberId)
    {
        Team = team;
        TeamId = team.Id;
        MemberId = memberId;
    }

    public Team Team { get; private set; }
    public int TeamId { get; private set; }
    public int MemberId { get; private set; }
}

/// <summary>What the sports director sets for a practice window.</summary>
public record PracticeWindowData(DateOnly From, DateOnly To, int MinutesPerWeek, int PlayModeId, bool ExcludePrimeTime, int[] CourtIds);

/// <summary>
/// Practice time of a team: from <see cref="From"/> to <see cref="To"/> (local dates of the club) the captain may book <see cref="MinutesPerWeek"/>
/// per calendar week (Monday to Sunday) with <see cref="PlayModeId"/>. Unused minutes don't carry over.
/// </summary>
public class TeamPracticeWindow : DomainEntity
{
#pragma warning disable CS8618
    private TeamPracticeWindow() { }
#pragma warning restore CS8618

    internal TeamPracticeWindow(Team team, PracticeWindowData data)
    {
        Team = team;
        TeamId = team.Id;
        From = data.From;
        To = data.To;
        MinutesPerWeek = data.MinutesPerWeek;
        PlayModeId = data.PlayModeId;
        ExcludePrimeTime = data.ExcludePrimeTime;
        CourtIds = data.CourtIds.Distinct().Order().ToArray();
    }

    public Team Team { get; private set; }
    public int TeamId { get; private set; }
    public DateOnly From { get; private set; }
    public DateOnly To { get; private set; }
    public int MinutesPerWeek { get; private set; }

    /// <summary>The play mode the practices are booked with. Its flags decide whether practice counts in the statistics and the booking limits.</summary>
    public int PlayModeId { get; private set; }

    /// <summary>No practice in the prime time of the club.</summary>
    public bool ExcludePrimeTime { get; private set; }

    /// <summary>The courts the team may practice on; empty: every court.</summary>
    public int[] CourtIds { get; private set; } = [];

    public PracticeWindowData ToData() => new(From, To, MinutesPerWeek, PlayModeId, ExcludePrimeTime, CourtIds);
}

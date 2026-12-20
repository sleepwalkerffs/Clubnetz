using Bookennis.Domain.Base;
using Bookennis.Domain.Exceptions;
using Bookennis.Global;

namespace Bookennis.Domain.Teams;

/// <summary>
/// A match of a team in the championship ("Meisterschaftsspiel"): against an opponent, at home or away, at a time on one day.
/// <para>
/// A home match books its courts (<see cref="CourtIds"/>) from the start to the planned end with <see cref="PlayModeId"/>: one booking per court,
/// marked with <c>Booking.TeamMatchId</c>. The bookings are planned, moved and cancelled with the match only. An away match books nothing: it
/// is listed for the team and the club.
/// </para>
/// <para>The sports director plans the matches of every team, the youth sports director those of youth teams (the rights of the team).</para>
/// </summary>
public class TeamMatch : TenantDomainEntity, IAggregateRoot
{
    public const int MaxOpponentLength = 100;
    public const int MaxRoundLength = 60;
    public const int MaxLocationLength = 150;
    public const int MaxCommentLength = 500;
    public const int MaxLineupSize = 20;
    public const int MaxCourts = 20;

    public enum ErrorCode
    {
        TeamMatchOpponentRequired = 0,
        TeamMatchTextTooLong = 1,
        TeamMatchTimeInvalid = 2,
        TeamMatchSpansDays = 3,
        TeamMatchOutsideSeason = 4,
        TeamMatchLineupSizeInvalid = 5,

        /// <summary>A home match needs at least one court and a play mode to book them with.</summary>
        TeamMatchCourtsRequired = 6,
        TeamMatchPlayModeRequired = 7,
        TeamMatchTooManyCourts = 8,

        /// <summary>The match has started: the members can't say anymore whether they can play.</summary>
        TeamMatchAnswersClosed = 9,

        /// <summary>More players in the lineup than the match needs (details: the lineup size).</summary>
        TeamMatchLineupTooLarge = 10,

        /// <summary>"We're done" only works while the match is running.</summary>
        TeamMatchNotRunning = 11,

        /// <summary>More substitutes than <see cref="MaxSubstitutes"/> (details: the maximum).</summary>
        TeamMatchTooManySubstitutes = 12,

        /// <summary>The last court of a home match can't be deleted on its own: the match is cancelled instead.</summary>
        TeamMatchLastCourt = 13,
    }

    public const int MaxSubstitutes = 10;

    /// <summary>
    /// What the sports director enters. <see cref="EndsAt"/>, <see cref="CourtIds"/> and <see cref="PlayModeId"/> are for home matches.
    /// <see cref="CourtTimes"/> gives a court its own time (courts 3 and 6 from 16:00, courts 4 and 5 from 18:00); the other courts are booked
    /// from <see cref="StartsAt"/> to <see cref="EndsAt"/>.
    /// </summary>
    public record MatchData(
        string Opponent,
        bool IsHome,
        DateTimeOffset StartsAt,
        DateTimeOffset? EndsAt,
        IReadOnlyCollection<int> CourtIds,
        int? PlayModeId,
        int LineupSize,
        string? Round,
        string? Location,
        string? Comment,
        IReadOnlyCollection<CourtTime>? CourtTimes = null)
    {
        /// <summary>
        /// Every court with its time (UTC), ordered by court, and for a home match its start and end spanning all courts. A court listed twice
        /// gets the first time. Throws when a court ends before it starts.
        /// </summary>
        public MatchData Normalized()
        {
            var startsAt = Utc(StartsAt);
            var endsAt = EndsAt is { } end ? Utc(end) : (DateTimeOffset?)null;
            if (!IsHome)
                return this with { StartsAt = startsAt, EndsAt = endsAt, CourtTimes = [] };

            var times = CourtIds.Concat(CourtTimes?.Select(c => c.CourtId) ?? []).Distinct().Order()
                .Select(id => CourtTimes?.FirstOrDefault(c => c.CourtId == id) is { } own
                    ? new CourtTime(id, Utc(own.From), Utc(own.To))
                    : new CourtTime(id, startsAt, endsAt ?? startsAt))
                .ToList();
            if (times.Any(t => t.To <= t.From))
                throw new PreconditionException(ErrorCode.TeamMatchTimeInvalid, "A court of the match must end after it starts");

            return times.Count == 0
                ? this with { StartsAt = startsAt, EndsAt = endsAt, CourtTimes = [] }
                : this with { StartsAt = times.Min(t => t.From), EndsAt = times.Max(t => t.To), CourtIds = times.ConvertAll(t => t.CourtId), CourtTimes = times };
        }

        /// <summary>UTC to the microsecond, as the database stores times: the court times (kept as JSON) compare equal to the bookings.</summary>
        private static DateTimeOffset Utc(DateTimeOffset value)
        {
            var utc = value.ToUniversalTime();
            return new DateTimeOffset(utc.Ticks - utc.Ticks % 10, TimeSpan.Zero);
        }
    }

    /// <summary>When a court of a home match is booked (UTC).</summary>
    public record CourtTime(int CourtId, DateTimeOffset From, DateTimeOffset To);

    private readonly List<TeamMatchAvailability> availabilities = new();
    private readonly List<TeamMatchLineupEntry> lineup = new();

#pragma warning disable CS8618
    private TeamMatch() { }
#pragma warning restore CS8618

    /// <summary>A new match of <paramref name="team"/>, validated like <see cref="Update"/>.</summary>
    /// <param name="team">The team that plays.</param>
    /// <param name="data">What the sports director entered.</param>
    /// <param name="localStartDate">The local date of the start in the club.</param>
    /// <param name="localEndDate">The local date of the end (of its last moment), the start date for a match without an end.</param>
    /// <param name="seasonFrom">The first day of the team's season.</param>
    /// <param name="seasonTo">The last day of the team's season.</param>
    public TeamMatch(Team team, MatchData data, DateOnly localStartDate, DateOnly localEndDate, DateOnly seasonFrom, DateOnly seasonTo)
    {
        ClubId = team.ClubId;
        TeamId = team.Id;
        Update(data, localStartDate, localEndDate, seasonFrom, seasonTo);
    }

    public int TeamId { get; private set; }
    public string Opponent { get; private set; } = "";
    public bool IsHome { get; private set; }

    /// <summary>The start (UTC).</summary>
    public DateTimeOffset StartsAt { get; private set; }

    /// <summary>The planned end (UTC) the courts are booked until. Optional for away matches.</summary>
    public DateTimeOffset? EndsAt { get; private set; }

    /// <summary>The courts of a home match, one booking each; empty for an away match.</summary>
    public int[] CourtIds { get; private set; } = [];

    /// <summary>When each court of a home match is booked; <see cref="StartsAt"/> and <see cref="EndsAt"/> span them. Empty for an away match.</summary>
    public List<CourtTime> CourtTimes { get; private set; } = [];

    /// <summary>When the court is booked: its own time, or the time of the match.</summary>
    public CourtTime TimeOf(int courtId)
        => CourtTimes.FirstOrDefault(c => c.CourtId == courtId) ?? new CourtTime(courtId, StartsAt, EndsAt ?? StartsAt);

    /// <summary>The play mode the courts of a home match are booked with; <c>null</c> for an away match.</summary>
    public int? PlayModeId { get; private set; }

    /// <summary>How many players the team needs on the day (4, 6, ...).</summary>
    public int LineupSize { get; private set; }

    /// <summary>League, group or round, e.g. "Landesliga A, Runde 3".</summary>
    public string? Round { get; private set; }

    /// <summary>Where an away match is played (club, address).</summary>
    public string? Location { get; private set; }

    public string? Comment { get; private set; }

    /// <summary>What the members of the team said: can they play?</summary>
    public IReadOnlyList<TeamMatchAvailability> Availabilities => availabilities.AsReadOnly();

    /// <summary>The players the captain picked, in order, and the substitutes.</summary>
    public IReadOnlyList<TeamMatchLineupEntry> Lineup => lineup.AsReadOnly();

    /// <summary>When the captain last published the lineup to the team. Before that, only the captain and the managers see it.</summary>
    public DateTimeOffset? LineupPublishedAt { get; private set; }

    /// <summary>When the members who had not answered were reminded to say whether they can play.</summary>
    public DateTimeOffset? AvailabilityReminderSentAt { get; private set; }

    public bool HasStarted(DateTimeOffset now) => StartsAt <= now;

    /// <summary>Running: started and the courts are still booked (an away match without an end is never running).</summary>
    public bool IsRunning(DateTimeOffset now) => StartsAt <= now && EndsAt > now;

    /// <summary>A member of the team says whether they can play. Until the match starts the answer can be changed.</summary>
    public void Answer(int memberId, TeamMatchAnswer answer, DateTimeOffset now)
    {
        if (HasStarted(now))
            throw new PreconditionException(ErrorCode.TeamMatchAnswersClosed, "The match has started");

        var existing = availabilities.FirstOrDefault(a => a.MemberId == memberId);
        if (existing is null)
            availabilities.Add(new TeamMatchAvailability(this, memberId, answer, now));
        else
            existing.Change(answer, now);
    }

    /// <summary>Removes the answer of a member (e.g. who left the team).</summary>
    public void RemoveAnswer(int memberId) => availabilities.RemoveAll(a => a.MemberId == memberId);

    /// <summary>
    /// Sets the lineup: the players in order (at most <see cref="LineupSize"/>) and the substitutes. A player is listed once; who is both is a player.
    /// <paramref name="publish"/> shows it to the team from now on (it stays visible when it is changed later).
    /// </summary>
    public void SetLineup(IReadOnlyList<int> players, IReadOnlyList<int> substitutes, bool publish, DateTimeOffset now)
    {
        var regular = players.Distinct().ToList();
        var bench = substitutes.Distinct().Where(id => !regular.Contains(id)).ToList();
        if (regular.Count > LineupSize)
            throw new PreconditionException(ErrorCode.TeamMatchLineupTooLarge, [LineupSize.ToString()], "Too many players in the lineup");
        if (bench.Count > MaxSubstitutes)
            throw new PreconditionException(ErrorCode.TeamMatchTooManySubstitutes, [MaxSubstitutes.ToString()], "Too many substitutes");

        lineup.Clear();
        lineup.AddRange(regular.Select((id, index) => new TeamMatchLineupEntry(this, id, index, false)));
        lineup.AddRange(bench.Select((id, index) => new TeamMatchLineupEntry(this, id, index, true)));
        if (publish)
            LineupPublishedAt = now;
    }

    /// <summary>The players of the lineup in order, without the substitutes.</summary>
    public List<int> LineupPlayers() => lineup.Where(l => !l.IsSubstitute).OrderBy(l => l.Position).Select(l => l.MemberId).ToList();

    public void MarkAvailabilityReminderSent(DateTimeOffset now) => AvailabilityReminderSentAt = now;

    /// <summary>The match moved to another day: the answers were for the old one, so everybody answers again.</summary>
    public void ClearAnswers() => availabilities.Clear();

    /// <summary>"We're done" on <paramref name="courtIds"/> (all courts when empty): they end at <paramref name="end"/>, the match with its last court.</summary>
    public void EndEarly(IReadOnlyCollection<int> courtIds, DateTimeOffset end, DateTimeOffset now)
    {
        if (!IsRunning(now))
            throw new PreconditionException(ErrorCode.TeamMatchNotRunning, "The match is not running");

        if (CourtIds.Length == 0)
        {
            if (end < EndsAt)
                EndsAt = end;
            return;
        }

        CourtTimes = CourtIds.Select(TimeOf)
            .Select(t => (courtIds.Count == 0 || courtIds.Contains(t.CourtId)) && end < t.To ? t with { To = end < t.From ? t.From : end } : t)
            .ToList();
        EndsAt = CourtTimes.Max(t => t.To);
    }

    /// <summary>
    /// A court of the match was given up (the club deleted its booking): the match goes on without it. The last court can't go, the match is
    /// cancelled instead.
    /// </summary>
    public void RemoveCourt(int courtId)
    {
        if (!CourtIds.Contains(courtId))
            return;
        if (CourtIds.Length == 1)
            throw new PreconditionException(ErrorCode.TeamMatchLastCourt, "The last court of a match can't be removed, cancel the match instead");

        CourtTimes = CourtIds.Where(id => id != courtId).Select(TimeOf).ToList();
        CourtIds = CourtTimes.Select(t => t.CourtId).ToArray();
        StartsAt = CourtTimes.Min(t => t.From);
        EndsAt = CourtTimes.Max(t => t.To);
    }

    /// <summary>Changes the match, validated like a new one. <see cref="MatchData.Normalized"/> is applied to <paramref name="data"/>: the local dates are those of its start and end.</summary>
    public void Update(MatchData data, DateOnly localStartDate, DateOnly localEndDate, DateOnly seasonFrom, DateOnly seasonTo)
    {
        data = data.Normalized();
        var opponent = data.Opponent.CleanNullable()
            ?? throw new PreconditionException(ErrorCode.TeamMatchOpponentRequired, "A match needs an opponent");

        var round = data.Round.CleanNullable();
        var location = data.Location.CleanNullable();
        var comment = data.Comment.CleanNullable();
        if (opponent.Length > MaxOpponentLength || round?.Length > MaxRoundLength || location?.Length > MaxLocationLength || comment?.Length > MaxCommentLength)
            throw new PreconditionException(ErrorCode.TeamMatchTextTooLong, "A text of the match is too long");

        if (data.LineupSize is < 1 or > MaxLineupSize)
            throw new PreconditionException(ErrorCode.TeamMatchLineupSizeInvalid, [MaxLineupSize.ToString()], "The lineup size is invalid");

        if (data.EndsAt is { } end && end <= data.StartsAt)
            throw new PreconditionException(ErrorCode.TeamMatchTimeInvalid, "The match must end after it starts");

        if (localEndDate != localStartDate)
            throw new PreconditionException(ErrorCode.TeamMatchSpansDays, "A match must end on the day it starts");

        if (localStartDate < seasonFrom || localStartDate > seasonTo)
            throw new PreconditionException(ErrorCode.TeamMatchOutsideSeason, "The match must lie in the season of the team");

        var courtIds = data.IsHome ? data.CourtIds.Distinct().Order().ToArray() : [];
        if (data.IsHome)
        {
            if (data.EndsAt is null)
                throw new PreconditionException(ErrorCode.TeamMatchTimeInvalid, "A home match needs a planned end");
            if (courtIds.Length == 0)
                throw new PreconditionException(ErrorCode.TeamMatchCourtsRequired, "A home match needs at least one court");
            if (courtIds.Length > MaxCourts)
                throw new PreconditionException(ErrorCode.TeamMatchTooManyCourts, [MaxCourts.ToString()], "Too many courts");
            if (data.PlayModeId is null)
                throw new PreconditionException(ErrorCode.TeamMatchPlayModeRequired, "A home match needs a play mode");
        }

        // A new start time: the reminder comes again before it (the job skips it when the start is too close)
        if (StartsAt != data.StartsAt.ToUniversalTime())
            AvailabilityReminderSentAt = null;

        Opponent = opponent;
        IsHome = data.IsHome;
        StartsAt = data.StartsAt.ToUniversalTime();
        EndsAt = data.EndsAt?.ToUniversalTime();
        CourtIds = courtIds;
        CourtTimes = data.IsHome ? data.CourtTimes!.ToList() : [];
        PlayModeId = data.IsHome ? data.PlayModeId : null;
        LineupSize = data.LineupSize;
        Round = round;
        Location = data.IsHome ? null : location;
        Comment = comment;

        // A smaller match keeps the first players of the lineup, the others become substitutes
        var players = LineupPlayers();
        if (players.Count > LineupSize)
        {
            var bench = players.Skip(LineupSize).Concat(lineup.Where(l => l.IsSubstitute).OrderBy(l => l.Position).Select(l => l.MemberId)).Take(MaxSubstitutes).ToList();
            SetLineup(players.Take(LineupSize).ToList(), bench, publish: false, DateTimeOffset.UtcNow);
        }
    }

    /// <summary>Whether the team has to be told: the match is somewhere else or at another time (home or away).</summary>
    public bool ScheduleDiffersFrom(MatchData data)
    {
        data = data.Normalized();
        return IsHome != data.IsHome || StartsAt != data.StartsAt || EndsAt != data.EndsAt;
    }

    /// <summary>Whether the courts have to be booked again: a home match whose time, courts or play mode changed, or that became or stopped being one.</summary>
    public bool BookingsDifferFrom(MatchData data)
    {
        data = data.Normalized();
        return IsHome != data.IsHome
               || (data.IsHome && (PlayModeId != data.PlayModeId
                                   || !CourtIds.Select(TimeOf).SequenceEqual(data.CourtTimes!)));
    }
}

public enum TeamMatchAnswer
{
    Yes = 0,
    No = 1,
    Maybe = 2,
}

/// <summary>A member of the team says whether they can play the match.</summary>
public class TeamMatchAvailability : DomainEntity
{
#pragma warning disable CS8618
    private TeamMatchAvailability() { }
#pragma warning restore CS8618

    internal TeamMatchAvailability(TeamMatch match, int memberId, TeamMatchAnswer answer, DateTimeOffset now)
    {
        TeamMatch = match;
        TeamMatchId = match.Id;
        MemberId = memberId;
        Change(answer, now);
    }

    public TeamMatch TeamMatch { get; private set; }
    public int TeamMatchId { get; private set; }
    public int MemberId { get; private set; }
    public TeamMatchAnswer Answer { get; private set; }
    public DateTimeOffset AnsweredAt { get; private set; }

    internal void Change(TeamMatchAnswer answer, DateTimeOffset now)
    {
        Answer = answer;
        AnsweredAt = now.ToUniversalTime();
    }
}

/// <summary>A player of the lineup (<see cref="Position"/> 0 = first) or a substitute.</summary>
public class TeamMatchLineupEntry : DomainEntity
{
#pragma warning disable CS8618
    private TeamMatchLineupEntry() { }
#pragma warning restore CS8618

    internal TeamMatchLineupEntry(TeamMatch match, int memberId, int position, bool isSubstitute)
    {
        TeamMatch = match;
        TeamMatchId = match.Id;
        MemberId = memberId;
        Position = position;
        IsSubstitute = isSubstitute;
    }

    public TeamMatch TeamMatch { get; private set; }
    public int TeamMatchId { get; private set; }
    public int MemberId { get; private set; }
    public int Position { get; private set; }
    public bool IsSubstitute { get; private set; }
}

using Bookennis.Domain.Bookings;
using Bookennis.Domain.Courts;
using Bookennis.Domain.Exceptions;
using Bookennis.Domain.Teams;
using Bookennis.Global.Intervals;
using FluentAssertions;
using Xunit;

namespace Bookennis.Domain.Tests.Teams;

public class TeamMatchTests
{
    private static readonly DateOnly SeasonFrom = new(2037, 4, 1);
    private static readonly DateOnly SeasonTo = new(2037, 9, 30);
    private static readonly DateOnly Day = new(2037, 5, 9);
    private static readonly DateTimeOffset Start = new(2037, 5, 9, 9, 0, 0, TimeSpan.Zero);

    private static TeamMatch.MatchData Home(int lineupSize = 4, int[]? courts = null, DateTimeOffset? end = null)
        => new("TC Gegner", true, Start, end ?? Start.AddHours(8), courts ?? [2, 1], 5, lineupSize, " Runde 1 ", "ignored for home", null);

    private static TeamMatch NewMatch(TeamMatch.MatchData? data = null, DateOnly? day = null)
        => new(new Team(1, 7, "Herren 1", Sport.Tennis, false, 0), data ?? Home(), day ?? Day, day ?? Day, SeasonFrom, SeasonTo);

    private static void Throws(Action act, TeamMatch.ErrorCode code)
        => act.Should().Throw<PreconditionException>().Which.ErrorCode.Should().Be(code.ToString());

    [Fact]
    public void New_AHomeMatch_KeepsTheCourtsInOrder_AndNoLocation()
    {
        var match = NewMatch();

        match.CourtIds.Should().Equal(1, 2);
        match.Round.Should().Be("Runde 1");
        match.Location.Should().BeNull();
        match.PlayModeId.Should().Be(5);
    }

    [Fact]
    public void New_AnAwayMatch_HasNoCourtsOrPlayMode()
    {
        var match = NewMatch(new TeamMatch.MatchData("TC Gegner", false, Start, null, [1], 5, 6, null, "Hauptplatz", null));

        match.CourtIds.Should().BeEmpty();
        match.PlayModeId.Should().BeNull();
        match.EndsAt.Should().BeNull();
        match.Location.Should().Be("Hauptplatz");
    }

    [Fact]
    public void New_TheRulesOfAMatch()
    {
        Throws(() => NewMatch(Home() with { Opponent = "  " }), TeamMatch.ErrorCode.TeamMatchOpponentRequired);
        Throws(() => NewMatch(Home(end: Start)), TeamMatch.ErrorCode.TeamMatchTimeInvalid);
        Throws(() => NewMatch(Home() with { EndsAt = null }), TeamMatch.ErrorCode.TeamMatchTimeInvalid);
        Throws(() => NewMatch(Home(courts: [])), TeamMatch.ErrorCode.TeamMatchCourtsRequired);
        Throws(() => NewMatch(Home() with { PlayModeId = null }), TeamMatch.ErrorCode.TeamMatchPlayModeRequired);
        Throws(() => NewMatch(Home(lineupSize: 0)), TeamMatch.ErrorCode.TeamMatchLineupSizeInvalid);
        Throws(() => NewMatch(day: SeasonTo.AddDays(1)), TeamMatch.ErrorCode.TeamMatchOutsideSeason);
        Throws(() => new TeamMatch(new Team(1, 7, "H", Sport.Tennis, false, 0), Home(), Day, Day.AddDays(1), SeasonFrom, SeasonTo), TeamMatch.ErrorCode.TeamMatchSpansDays);
    }

    [Fact]
    public void BookingsDifferFrom_OnlyTimeCourtsPlayModeOrHomeAway()
    {
        var match = NewMatch();

        match.BookingsDifferFrom(Home() with { Opponent = "Other", Comment = "x", LineupSize = 6 }).Should().BeFalse();
        match.BookingsDifferFrom(Home(courts: [1, 2])).Should().BeFalse("the order of the courts doesn't matter");
        match.BookingsDifferFrom(Home(courts: [1])).Should().BeTrue();
        match.BookingsDifferFrom(Home(end: Start.AddHours(6))).Should().BeTrue();
        match.BookingsDifferFrom(Home() with { PlayModeId = 9 }).Should().BeTrue();
        match.BookingsDifferFrom(Home() with { IsHome = false }).Should().BeTrue();
    }

    [Fact]
    public void Answer_UntilTheStart_ThenClosed()
    {
        var match = NewMatch();

        match.Answer(10, TeamMatchAnswer.Yes, Start.AddDays(-2));
        match.Answer(10, TeamMatchAnswer.No, Start.AddDays(-1));

        match.Availabilities.Should().ContainSingle().Which.Answer.Should().Be(TeamMatchAnswer.No);
        Throws(() => match.Answer(11, TeamMatchAnswer.Yes, Start), TeamMatch.ErrorCode.TeamMatchAnswersClosed);
    }

    [Fact]
    public void SetLineup_PlayersInOrder_SubstitutesApart_AtMostTheLineupSize()
    {
        var match = NewMatch(Home(lineupSize: 2));

        match.SetLineup([3, 1, 3], [1, 7], publish: false, Start.AddDays(-1));

        match.LineupPlayers().Should().Equal(3, 1);
        match.Lineup.Where(l => l.IsSubstitute).Select(l => l.MemberId).Should().Equal(7);
        match.LineupPublishedAt.Should().BeNull();
        Throws(() => match.SetLineup([1, 2, 3], [], false, Start), TeamMatch.ErrorCode.TeamMatchLineupTooLarge);
        Throws(() => match.SetLineup([1], Enumerable.Range(10, TeamMatch.MaxSubstitutes + 1).ToList(), false, Start), TeamMatch.ErrorCode.TeamMatchTooManySubstitutes);
    }

    [Fact]
    public void Update_ASmallerMatch_MovesTheLastPlayersToTheSubstitutes()
    {
        var match = NewMatch(Home(lineupSize: 3));
        match.SetLineup([1, 2, 3], [4], publish: true, Start.AddDays(-1));

        match.Update(Home(lineupSize: 2), Day, Day, SeasonFrom, SeasonTo);

        match.LineupPlayers().Should().Equal(1, 2);
        match.Lineup.Where(l => l.IsSubstitute).OrderBy(l => l.Position).Select(l => l.MemberId).Should().Equal(3, 4);
    }

    [Fact]
    public void EndEarly_OnlyWhileRunning_NeverLater()
    {
        var match = NewMatch();

        Throws(() => match.EndEarly([], Start.AddHours(2), Start.AddHours(-1)), TeamMatch.ErrorCode.TeamMatchNotRunning);

        match.EndEarly([], Start.AddHours(10), Start.AddHours(1));
        match.EndsAt.Should().Be(Start.AddHours(8));
        match.EndEarly([], Start.AddHours(5), Start.AddHours(4.5));
        match.EndsAt.Should().Be(Start.AddHours(5));
    }

    [Fact]
    public void Booking_EndMatchEarly_ShortensOnlyWithinItsTime()
    {
        var booking = new Booking(1, 1, 5, new DateTimeOffsetInterval(Start, Start.AddHours(8)), "UTC");
        booking.MarkAsTeamMatch(3, 4);

        booking.EndMatchEarly(Start.AddHours(9));
        booking.Interval.To.Should().Be(Start.AddHours(8));
        booking.EndMatchEarly(Start.AddHours(5));
        booking.Interval.To.Should().Be(Start.AddHours(5));
        booking.IsTeamPractice.Should().BeFalse();
        booking.IsTeamMatch.Should().BeTrue();
    }

    [Fact]
    public void CourtTimes_EachCourtItsOwnTime_TheMatchSpansThem()
    {
        // Courts 1 and 2 from 9 to 17 (the match time), court 3 from 11 to 19
        var data = Home(courts: [1, 2, 3]) with { CourtTimes = [new TeamMatch.CourtTime(3, Start.AddHours(2), Start.AddHours(10))] };

        var match = NewMatch(data);

        match.StartsAt.Should().Be(Start);
        match.EndsAt.Should().Be(Start.AddHours(10));
        match.TimeOf(1).Should().Be(new TeamMatch.CourtTime(1, Start, Start.AddHours(8)));
        match.TimeOf(3).Should().Be(new TeamMatch.CourtTime(3, Start.AddHours(2), Start.AddHours(10)));
        match.BookingsDifferFrom(data).Should().BeFalse();
        match.BookingsDifferFrom(data with { CourtTimes = [new TeamMatch.CourtTime(3, Start.AddHours(3), Start.AddHours(10))] }).Should().BeTrue();
        Throws(() => NewMatch(data with { CourtTimes = [new TeamMatch.CourtTime(3, Start.AddHours(2), Start.AddHours(2))] }), TeamMatch.ErrorCode.TeamMatchTimeInvalid);
    }

    [Fact]
    public void EndEarly_OneCourt_TheMatchEndsWithTheLastCourt()
    {
        var match = NewMatch(Home(courts: [1, 2]));

        match.EndEarly([1], Start.AddHours(3), Start.AddHours(2.5));

        match.TimeOf(1).To.Should().Be(Start.AddHours(3));
        match.TimeOf(2).To.Should().Be(Start.AddHours(8));
        match.EndsAt.Should().Be(Start.AddHours(8));
    }

    [Fact]
    public void RemoveCourt_TheMatchGoesOnWithout_ButNotWithoutAnyCourt()
    {
        var match = NewMatch(Home(courts: [1, 2]) with { CourtTimes = [new TeamMatch.CourtTime(1, Start.AddHours(-1), Start.AddHours(8))] });

        match.RemoveCourt(1);

        match.CourtIds.Should().Equal(2);
        match.StartsAt.Should().Be(Start);
        Throws(() => match.RemoveCourt(2), TeamMatch.ErrorCode.TeamMatchLastCourt);
    }
}

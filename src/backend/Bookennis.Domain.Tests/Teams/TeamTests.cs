using System.Drawing;
using Bookennis.Domain.Bookings;
using Bookennis.Domain.Clubs;
using Bookennis.Domain.Courts;
using Bookennis.Domain.Exceptions;
using Bookennis.Domain.Members;
using Bookennis.Domain.Teams;
using Bookennis.Global.Intervals;
using FluentAssertions;
using Xunit;

namespace Bookennis.Domain.Tests.Teams;

public class TeamTests
{
    private static readonly DateOnly SeasonFrom = new(2037, 4, 1);
    private static readonly DateOnly SeasonTo = new(2037, 9, 30);

    private static Team NewTeam(params int[] members)
    {
        var team = new Team(1, 7, "Herren 1", Sport.Tennis, false, 0);
        team.AddMembers(members);
        return team;
    }

    private static PracticeWindowData Window(DateOnly from, DateOnly to, int minutes = 240, bool excludePrimeTime = false, int[]? courts = null)
        => new(from, to, minutes, 3, excludePrimeTime, courts ?? []);

    private static void Throws(Action act, Team.ErrorCode code)
        => act.Should().Throw<PreconditionException>().Which.ErrorCode.Should().Be(code.ToString());

    [Fact]
    public void Create_CleansTheName_AndRejectsEmptyOrLongNames()
    {
        new Team(1, 7, "  Damen 1 ", Sport.Tennis, false, 0).Name.Should().Be("Damen 1");
        Throws(() => new Team(1, 7, " ", Sport.Tennis, false, 0), Team.ErrorCode.TeamNameRequired);
        Throws(() => new Team(1, 7, new string('x', Team.MaxNameLength + 1), Sport.Tennis, false, 0), Team.ErrorCode.TeamNameTooLong);
    }

    [Fact]
    public void AddMembers_SkipsMembersAlreadyInTheTeam()
    {
        var team = NewTeam(1, 2);

        team.AddMembers([2, 3, 3]);

        team.Members.Select(m => m.MemberId).Should().BeEquivalentTo([1, 2, 3]);
    }

    [Fact]
    public void SetCaptain_MustBeAMemberOfTheTeam_AndCanBeCleared()
    {
        var team = NewTeam(1, 2);

        Throws(() => team.SetCaptain(9), Team.ErrorCode.TeamCaptainNotInTeam);

        team.SetCaptain(2);
        team.CaptainMemberId.Should().Be(2);

        team.SetCaptain(null);
        team.CaptainMemberId.Should().BeNull();
    }

    [Fact]
    public void RemoveMember_TheCaptainLeaves_TheTeamHasNoCaptain()
    {
        var team = NewTeam(1, 2);
        team.SetCaptain(1);

        team.RemoveMember(2);
        team.CaptainMemberId.Should().Be(1, "another member left");

        team.RemoveMember(1);
        team.CaptainMemberId.Should().BeNull("a new captain is picked on purpose");
        team.Members.Select(m => m.MemberId).Should().BeEmpty();
    }

    [Fact]
    public void SetPracticeWindows_MustLieInTheSeason_AndNotOverlap()
    {
        var team = NewTeam();

        Throws(() => team.SetPracticeWindows([Window(SeasonFrom.AddDays(-1), SeasonTo)], SeasonFrom, SeasonTo), Team.ErrorCode.TeamPracticeWindowOutsideSeason);
        Throws(() => team.SetPracticeWindows([Window(new(2037, 5, 1), new(2037, 4, 1))], SeasonFrom, SeasonTo), Team.ErrorCode.TeamPracticeWindowInvalid);
        Throws(() => team.SetPracticeWindows([Window(SeasonFrom, SeasonTo, minutes: 0)], SeasonFrom, SeasonTo), Team.ErrorCode.TeamPracticeWindowInvalid);
        Throws(() => team.SetPracticeWindows([Window(new(2037, 4, 1), new(2037, 6, 30)), Window(new(2037, 6, 30), new(2037, 8, 31))], SeasonFrom, SeasonTo),
            Team.ErrorCode.TeamPracticeWindowsOverlap);

        team.SetPracticeWindows([Window(new(2037, 8, 1), new(2037, 8, 31)), Window(new(2037, 4, 1), new(2037, 6, 30))], SeasonFrom, SeasonTo);
        team.PracticeWindows.Select(w => w.From).Should().Equal(new DateOnly(2037, 4, 1), new DateOnly(2037, 8, 1));
    }

    [Fact]
    public void EnsurePracticeAllowed_ChecksWindowCourtPrimeTimeAndTheMinutesOfTheWeek()
    {
        var team = NewTeam();
        team.SetPracticeWindows([Window(new(2037, 4, 1), new(2037, 6, 30), minutes: 240, excludePrimeTime: true, courts: [5, 6])], SeasonFrom, SeasonTo);
        var day = new DateOnly(2037, 5, 12);

        team.EnsurePracticeAllowed(day, day, 5, false, 120, 120).MinutesPerWeek.Should().Be(240, "exactly the rest of the week fits");

        Throws(() => team.EnsurePracticeAllowed(new(2037, 7, 1), new(2037, 7, 1), 5, false, 60, 0), Team.ErrorCode.TeamPracticeOutsideWindow);
        Throws(() => team.EnsurePracticeAllowed(day, day, 7, false, 60, 0), Team.ErrorCode.TeamPracticeCourtNotAllowed);
        Throws(() => team.EnsurePracticeAllowed(day, day, 5, true, 60, 0), Team.ErrorCode.TeamPracticeInPrimeTime);
        Throws(() => team.EnsurePracticeAllowed(day, day.AddDays(1), 5, false, 60, 0), Team.ErrorCode.TeamPracticeSpansDays);

        var exceeded = () => team.EnsurePracticeAllowed(day, day, 5, false, 90, 180);
        exceeded.Should().Throw<PreconditionException>().Which.ErrorDetails.Should().Equal("60", "240");
    }

    [Fact]
    public void CopyTo_KeepsTheEnrolledMembersAndTheCaptain_AndMovesThePracticeTime()
    {
        var team = NewTeam(1, 2, 3);
        team.SetCaptain(2);
        team.SetPracticeWindows([Window(new(2037, 4, 1), new(2037, 6, 30)), Window(new(2037, 9, 1), new(2037, 9, 30))], SeasonFrom, SeasonTo);

        // The next season starts a year later and ends a week earlier
        var copy = team.CopyTo(8, new HashSet<int> { 2, 3 }, 365, new DateOnly(2038, 4, 1), new DateOnly(2038, 9, 23));

        copy.SeasonId.Should().Be(8);
        copy.Name.Should().Be("Herren 1");
        copy.Members.Select(m => m.MemberId).Should().BeEquivalentTo([2, 3]);
        copy.CaptainMemberId.Should().Be(2);
        copy.PracticeWindows.Select(w => (w.From, w.To)).Should().Equal(
            (new DateOnly(2038, 4, 1), new DateOnly(2038, 6, 30)),
            (new DateOnly(2038, 9, 1), new DateOnly(2038, 9, 23)));
    }

    [Fact]
    public void CopyTo_TheCaptainIsNotEnrolledAnymore_TheCopyHasNoCaptain()
    {
        var team = NewTeam(1, 2);
        team.SetCaptain(1);

        team.CopyTo(8, new HashSet<int> { 2 }, 365, new DateOnly(2038, 4, 1), new DateOnly(2038, 9, 30)).CaptainMemberId.Should().BeNull();
    }

    [Fact]
    public void Booking_JoinAndLeavePractice_OnlyForTeamPractices()
    {
        var interval = new DateTimeOffsetInterval(new DateTimeOffset(2037, 5, 12, 10, 0, 0, TimeSpan.Zero), new DateTimeOffset(2037, 5, 12, 12, 0, 0, TimeSpan.Zero));
        var booking = new Booking(1, 5, 3, interval, "UTC", [1]);

        var join = () => booking.JoinPractice(2);
        join.Should().Throw<InvalidOperationException>("a normal booking is changed through the booking rules");

        booking.MarkAsTeamPractice(9);
        booking.JoinPractice(2);
        booking.JoinPractice(2);
        booking.Players.Select(p => p.MemberId).Should().Equal(1, 2);

        booking.LeavePractice(1);
        booking.Players.Select(p => p.MemberId).Should().Equal(2);
    }

    [Theory]
    [InlineData(true, null, null, true, true)]
    [InlineData(false, null, null, false, false)]
    [InlineData(false, true, false, true, false)]
    [InlineData(true, false, true, false, false)]
    [InlineData(false, true, true, true, true)]
    public void PlayMode_CountingFlags_FollowTheOldFlagWhenNotSent_AndRankingNeedsStatistics(
        bool charging, bool? statistics, bool? ranking, bool expectedStatistics, bool expectedRanking)
    {
        var club = new Club("Club", new TimeOnlyInterval(new TimeOnly(7, 0), new TimeOnly(22, 0)), new TimeOnlyInterval(new TimeOnly(18, 0), new TimeOnly(20, 0)), []);

        var playMode = club.AddPlayMode(new Club.PlayModeDto([MemberRole.User], Color.Brown, null, charging, "Practice", null, false, false, null, false, statistics, ranking));

        playMode.IsChargingBookingSubscription.Should().Be(charging);
        playMode.CountsInStatistics.Should().Be(expectedStatistics);
        playMode.CountsForRanking.Should().Be(expectedRanking);
    }
}

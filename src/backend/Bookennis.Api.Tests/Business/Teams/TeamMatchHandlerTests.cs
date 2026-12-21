using Bookennis.Api.Business.Clubs;
using Bookennis.Api.Business.Teams;
using Bookennis.Api.Infrastructure.Exceptions;
using Bookennis.Domain.Bookings;
using Bookennis.Domain.Exceptions;
using Bookennis.Domain.Members;
using Bookennis.Domain.Teams;
using Bookennis.Global.Intervals;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using NSubstitute;
using NSubstitute.ClearExtensions;
using Xunit;
using SharedAnswer = Bookennis.Shared.Controller.Teams.TeamMatchAnswer;

namespace Bookennis.Api.Tests.Business.Teams;

public class TeamMatchHandlerTests : TestBase
{
    private readonly ITeamMatchPushNotifier notifier;

    public TeamMatchHandlerTests(TestFixture fixture) : base(fixture)
    {
        TeamSeed.UseRealBookingRules(GetInstance<IBookingDomainService>());
        notifier = GetInstance<ITeamMatchPushNotifier>();
        notifier.ClearSubstitute();
    }

    private sealed record Setup(int SeasonId, int PlayModeId, Team Team, int CaptainUser, int Captain, int PlayerUser, int Player, ClubRegion Region);

    /// <summary>A team with a captain and a player in the active season, and a play mode for matches.</summary>
    private async Task<Setup> Arrange()
    {
        var season = await QueryAsync(TeamSeed.AddActiveSeason);
        var playModeId = await QueryAsync(TeamSeed.AddPracticePlayMode);
        var (captainUser, captain) = await QueryAsync(ctx => TeamSeed.AddMember(ctx, "captain", [MemberRole.User], season.Id));
        var (playerUser, player) = await QueryAsync(ctx => TeamSeed.AddMember(ctx, "player", [MemberRole.User], season.Id));
        var team = await QueryAsync(ctx => TeamSeed.AddTeam(ctx, season.Id, "Herren 1", members: [captain, player], captain: captain));
        var region = await QueryAsync(ctx => ctx.GetClubRegion(TestDataSeed.ClubId, CancellationToken.None));
        return new Setup(season.Id, playModeId, team, captainUser, captain, playerUser, player, region);
    }

    private static DateOnly Saturday(ClubRegion region) => region.StartOfWeek(TeamSeed.Today.AddDays(7)).AddDays(5);

    private static DateTimeOffsetInterval At(ClubRegion region, DateOnly date, int fromHour, int toHour)
        => new(region.At(date, new TimeOnly(fromHour, 0)).ToUniversalTime(), region.At(date, new TimeOnly(toHour, 0)).ToUniversalTime());

    private static TeamMatch.MatchData Home(Setup s, DateTimeOffsetInterval interval, int[]? courts = null, int lineupSize = 4)
        => new("TC Gegner", true, interval.From, interval.To, courts ?? [TestDataSeed.Court1Id, TestDataSeed.Court2Id], s.PlayModeId, lineupSize, "Runde 1", null, null);

    private SaveTeamMatch Save(Setup s, TeamMatch.MatchData data, int? matchId = null, int? userId = null, bool dryRun = false, IReadOnlyCollection<int>? confirmed = null)
        => new(TestDataSeed.ClubId, userId ?? TestDataSeed.AdminId, s.Team.Id, matchId, data, dryRun, confirmed ?? []);

    private async Task<int> AddMemberBooking(ClubRegion region, DateTimeOffsetInterval interval, int courtId = TestDataSeed.Court1Id)
        => await QueryAsync(async ctx =>
        {
            var playModeId = ctx.PlayModes.First(p => p.Name == "Single").Id;
            var booking = new Booking(TestDataSeed.ClubId, courtId, playModeId, interval, region.TimeZoneId, [TestDataSeed.Member2Id]);
            ctx.Add(booking);
            await ctx.SaveChangesAsync();
            return booking.Id;
        });

    /// <summary>A home match that runs now (planned in the past, which the handler would refuse): started an hour ago, booked until in three hours.</summary>
    private async Task<int> AddRunningMatch(Setup s)
        => await QueryAsync(async ctx =>
        {
            var team = await ctx.Teams.Include(t => t.Members).SingleAsync(t => t.Id == s.Team.Id);
            var now = DateTimeOffset.UtcNow;
            var start = now.AddMinutes(-60);
            var end = now.AddHours(3);
            var date = s.Region.LocalDate(start);
            var match = new TeamMatch(team, new TeamMatch.MatchData("TC Gegner", true, start, end, [TestDataSeed.Court1Id, TestDataSeed.Court2Id], s.PlayModeId, 4, null, null, null), date, date, TeamSeed.Today.AddDays(-30), TeamSeed.Today.AddDays(300));
            ctx.Add(match);
            await ctx.SaveChangesAsync();
            foreach (var court in match.CourtIds)
            {
                var booking = new Booking(TestDataSeed.ClubId, court, s.PlayModeId, new DateTimeOffsetInterval(start, end), s.Region.TimeZoneId);
                booking.MarkAsTeamMatch(team.Id, match.Id);
                ctx.Add(booking);
            }

            await ctx.SaveChangesAsync();
            return match.Id;
        });

    // ---- Planning ----

    [Fact]
    public async Task SaveTeamMatch_AHomeMatch_BooksItsCourts_AndTellsTheTeam()
    {
        var s = await Arrange();
        var saturday = Saturday(s.Region);

        var result = await SendAsync(Save(s, Home(s, At(s.Region, saturday, 9, 17))));

        result.Match.Should().NotBeNull();
        var bookings = await QueryAsync(ctx => ctx.Bookings.Where(b => b.TeamMatchId == result.Match!.Id).ToListAsync());
        bookings.Select(b => b.CourtId).Should().BeEquivalentTo([TestDataSeed.Court1Id, TestDataSeed.Court2Id]);
        bookings.Should().AllSatisfy(b =>
        {
            b.TeamId.Should().Be(s.Team.Id);
            b.PlayModeId.Should().Be(s.PlayModeId);
            b.Interval.From.Should().Be(At(s.Region, saturday, 9, 17).From);
        });
        result.Match!.Courts.Should().AllSatisfy(c => c.BookingId.Should().NotBeNull());
        await notifier.Received(1).MatchPlanned(result.Match.Id, TestDataSeed.AdminId, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task SaveTeamMatch_APlayModeWithAFixedLength_BooksTheWholeMatch()
    {
        var s = await Arrange();
        await QueryAsync(async ctx =>
        {
            var playMode = await ctx.PlayModes.SingleAsync(p => p.Id == s.PlayModeId);
            playMode.Update(playMode.AllowedRoles, playMode.Color, playMode.FixedPlayerCount, playMode.IsChargingBookingSubscription, playMode.Name,
                TimeSpan.FromMinutes(90), playMode.CanOverbook, playMode.CommentAllowed, playMode.MaxBookingsPerSeason, playMode.AllowRecurring,
                playMode.CountsInStatistics, playMode.CountsForRanking);
            await ctx.SaveChangesAsync();
            return 0;
        });

        var result = await SendAsync(Save(s, Home(s, At(s.Region, Saturday(s.Region), 9, 15))));

        (await QueryAsync(ctx => ctx.Bookings.CountAsync(b => b.TeamMatchId == result.Match!.Id))).Should().Be(2);
    }

    [Fact]
    public async Task SaveTeamMatch_AnAwayMatch_BooksNothing()
    {
        var s = await Arrange();
        var start = At(s.Region, Saturday(s.Region), 9, 17).From;

        var result = await SendAsync(Save(s, new TeamMatch.MatchData("TC Auswärts", false, start, null, [TestDataSeed.Court1Id], s.PlayModeId, 6, null, "Hauptstraße 1", null)));

        result.Match!.IsHome.Should().BeFalse();
        result.Match.Courts.Should().BeEmpty();
        result.Match.Location.Should().Be("Hauptstraße 1");
        (await QueryAsync(ctx => ctx.Bookings.CountAsync(b => b.TeamMatchId != null))).Should().Be(0);
    }

    [Fact]
    public async Task SaveTeamMatch_TheCaptain_MayNotPlanMatches()
    {
        var s = await Arrange();

        var act = () => SendAsync(Save(s, Home(s, At(s.Region, Saturday(s.Region), 9, 17)), userId: s.CaptainUser));

        await act.Should().ThrowAsync<AccessDeniedException>();
    }

    [Fact]
    public async Task SaveTeamMatch_ABookingOnTheCourts_IsListed_AndOnlyDeletedWhenConfirmed()
    {
        var s = await Arrange();
        var saturday = Saturday(s.Region);
        var memberBooking = await AddMemberBooking(s.Region, At(s.Region, saturday, 10, 11));
        var data = Home(s, At(s.Region, saturday, 9, 17));

        var dryRun = await SendAsync(Save(s, data, dryRun: true));
        dryRun.CourtErrors.Should().BeEmpty();
        dryRun.BookingsToRemove.Should().ContainSingle().Which.BookingId.Should().Be(memberBooking);
        dryRun.BookingsToRemove[0].PlayerNames.Should().ContainSingle();

        var unconfirmed = () => SendAsync(Save(s, data));
        (await unconfirmed.Should().ThrowAsync<PreconditionException>()).Which.ErrorCode.Should().Be(nameof(TeamMatchErrorCode.TeamMatchHasConflictingBookings));
        (await QueryAsync(ctx => ctx.Bookings.AnyAsync(b => b.Id == memberBooking))).Should().BeTrue();

        // Confirmed: the courts are booked over it; the booking itself is deleted and its players told by DeleteIntersectingBookings when the
        // domain events are dispatched (not in these tests), like for any overbooking play mode
        await SendAsync(Save(s, data, confirmed: [memberBooking]));

        (await QueryAsync(ctx => ctx.Bookings.CountAsync(b => b.TeamMatchId != null))).Should().Be(2);
    }

    [Fact]
    public async Task SaveTeamMatch_OutsideTheOpeningHours_ListsTheCourts_AndBooksNothing()
    {
        var s = await Arrange();
        var data = Home(s, At(s.Region, Saturday(s.Region), 2, 4));

        var dryRun = await SendAsync(Save(s, data, dryRun: true));
        dryRun.CourtErrors.Should().HaveCount(2).And.AllSatisfy(e => e.ErrorCode.Should().Be(nameof(BookingDomainService.ErrorCode.OutsideClubOpeningHours)));

        var act = () => SendAsync(Save(s, data));
        (await act.Should().ThrowAsync<PreconditionException>()).Which.ErrorCode.Should().Be(nameof(TeamMatchErrorCode.TeamMatchCourtUnavailable));
        (await QueryAsync(ctx => ctx.TeamMatches.CountAsync())).Should().Be(0);
    }

    [Fact]
    public async Task SaveTeamMatch_OutsideTheTeamsSeason_Throws()
    {
        var s = await Arrange();
        var date = TeamSeed.Today.AddDays(400);

        var act = () => SendAsync(Save(s, Home(s, At(s.Region, date, 9, 17))));

        (await act.Should().ThrowAsync<PreconditionException>()).Which.ErrorCode.Should().Be(nameof(TeamMatch.ErrorCode.TeamMatchOutsideSeason));
    }

    [Fact]
    public async Task SaveTeamMatch_MovingTheMatch_BooksTheCourtsAgain_AndTellsTheTeam()
    {
        var s = await Arrange();
        var saturday = Saturday(s.Region);
        var created = await SendAsync(Save(s, Home(s, At(s.Region, saturday, 9, 17))));
        notifier.ClearReceivedCalls();

        var moved = await SendAsync(Save(s, Home(s, At(s.Region, saturday.AddDays(1), 10, 16), courts: [TestDataSeed.Court2Id]), matchId: created.Match!.Id));

        var bookings = await QueryAsync(ctx => ctx.Bookings.Where(b => b.TeamMatchId == created.Match.Id).ToListAsync());
        bookings.Should().ContainSingle().Which.CourtId.Should().Be(TestDataSeed.Court2Id);
        bookings[0].Interval.From.Should().Be(At(s.Region, saturday.AddDays(1), 10, 16).From);
        moved.Match!.Courts.Should().ContainSingle();
        await notifier.Received(1).MatchChanged(created.Match.Id, TestDataSeed.AdminId, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task SaveTeamMatch_CourtsWithTheirOwnTime_AreBookedThen_AndTheMatchSpansThem()
    {
        var s = await Arrange();
        var saturday = Saturday(s.Region);
        var late = At(s.Region, saturday, 11, 17);
        var data = Home(s, At(s.Region, saturday, 9, 15)) with { CourtTimes = [new TeamMatch.CourtTime(TestDataSeed.Court2Id, late.From, late.To)] };

        var result = await SendAsync(Save(s, data));

        var bookings = await QueryAsync(ctx => ctx.Bookings.Where(b => b.TeamMatchId == result.Match!.Id).OrderBy(b => b.CourtId).ToListAsync());
        bookings.Select(b => (b.CourtId, b.Interval.From, b.Interval.To)).Should().Equal(
            (TestDataSeed.Court1Id, At(s.Region, saturday, 9, 15).From, At(s.Region, saturday, 9, 15).To),
            (TestDataSeed.Court2Id, late.From, late.To));
        result.Match!.StartsAt.Should().Be(At(s.Region, saturday, 9, 15).From);
        result.Match.EndsAt.Should().Be(late.To);
        result.Match.Courts.Single(c => c.CourtId == TestDataSeed.Court2Id).From.Should().Be(late.From);
    }

    [Fact]
    public async Task DeleteBooking_ACourtOfAMatch_TheMatchGoesOnWithout_AndTheTeamIsTold()
    {
        var s = await Arrange();
        var created = await SendAsync(Save(s, Home(s, At(s.Region, Saturday(s.Region), 9, 17))));
        var bookings = await QueryAsync(ctx => ctx.Bookings.Where(b => b.TeamMatchId == created.Match!.Id).OrderBy(b => b.CourtId).Select(b => b.Id).ToListAsync());
        notifier.ClearReceivedCalls();

        await SendAsync(new Bookennis.Api.Business.Bookings.DeleteBooking(bookings[0]));
        var last = () => SendAsync(new Bookennis.Api.Business.Bookings.DeleteBooking(bookings[1]));

        (await QueryAsync(ctx => ctx.TeamMatches.SingleAsync())).CourtIds.Should().Equal(TestDataSeed.Court2Id);
        await notifier.Received(1).MatchChanged(created.Match!.Id, Arg.Any<int>(), Arg.Any<CancellationToken>());
        (await last.Should().ThrowAsync<PreconditionException>()).Which.ErrorCode.Should().Be(nameof(TeamMatch.ErrorCode.TeamMatchLastCourt));
    }

    [Fact]
    public async Task SaveTeamMatch_MovingTheMatch_KeepsTheLineupOnTheCourts()
    {
        var s = await Arrange();
        var saturday = Saturday(s.Region);
        var created = await SendAsync(Save(s, Home(s, At(s.Region, saturday, 9, 17))));
        await SendAsync(new SetTeamMatchLineup(TestDataSeed.ClubId, s.CaptainUser, s.Team.Id, created.Match!.Id, [s.Captain, s.Player], [], true));

        await SendAsync(Save(s, Home(s, At(s.Region, saturday, 10, 18)), matchId: created.Match.Id));

        var players = await QueryAsync(ctx => ctx.Bookings.Where(b => b.TeamMatchId == created.Match.Id).OrderBy(b => b.CourtId).Select(b => b.Players.Select(p => p.MemberId).ToList()).ToListAsync());
        players.Should().BeEquivalentTo(new[] { new[] { s.Captain }, new[] { s.Player } }, o => o.WithStrictOrdering());
    }

    [Fact]
    public async Task SaveTeamMatch_ASmallerLineup_TakesTheLastPlayerOffTheCourts()
    {
        var s = await Arrange();
        var data = Home(s, At(s.Region, Saturday(s.Region), 9, 17));
        var created = await SendAsync(Save(s, data));
        await SendAsync(new SetTeamMatchLineup(TestDataSeed.ClubId, s.CaptainUser, s.Team.Id, created.Match!.Id, [s.Captain, s.Player], [], true));

        var saved = await SendAsync(Save(s, data with { LineupSize = 1 }, matchId: created.Match.Id));

        saved.Match!.Lineup.Should().ContainSingle(p => p.IsSubstitute).Which.MemberId.Should().Be(s.Player);
        var players = await QueryAsync(ctx => ctx.Bookings.Where(b => b.TeamMatchId == created.Match.Id).SelectMany(b => b.Players.Select(p => p.MemberId)).ToListAsync());
        players.Should().Equal(s.Captain);
    }

    [Fact]
    public async Task SaveTeamMatch_AnotherTeamsMatchOnTheCourts_IsACourtError_AndNeverReplaced()
    {
        var s = await Arrange();
        var interval = At(s.Region, Saturday(s.Region), 9, 17);
        var other = await QueryAsync(ctx => TeamSeed.AddTeam(ctx, s.SeasonId, "Damen 1"));
        var theirs = await SendAsync(new SaveTeamMatch(TestDataSeed.ClubId, TestDataSeed.AdminId, other.Id, null, Home(s, interval, courts: [TestDataSeed.Court1Id]), false, []));
        var theirBooking = await QueryAsync(ctx => ctx.Bookings.Where(b => b.TeamMatchId == theirs.Match!.Id).Select(b => b.Id).SingleAsync());

        var dry = await SendAsync(Save(s, Home(s, interval), dryRun: true));
        var act = () => SendAsync(Save(s, Home(s, interval), confirmed: [theirBooking]));

        dry.BookingsToRemove.Should().BeEmpty();
        dry.CourtErrors.Should().ContainSingle().Which.Should().Match<Bookennis.Shared.Controller.Teams.TeamMatchCourtErrorDto>(e =>
            e.CourtId == TestDataSeed.Court1Id && e.ErrorCode == nameof(TeamMatchErrorCode.TeamMatchCourtHasMatch) && e.Details.Single() == "Damen 1");
        (await act.Should().ThrowAsync<PreconditionException>()).Which.ErrorCode.Should().Be(nameof(TeamMatchErrorCode.TeamMatchCourtUnavailable));
        (await QueryAsync(ctx => ctx.Bookings.AnyAsync(b => b.Id == theirBooking))).Should().BeTrue();
    }

    [Fact]
    public async Task SaveTeamMatch_AnAwayMatchOnAnotherDay_TellsTheTeam_AndTheyAnswerAgain()
    {
        var s = await Arrange();
        var saturday = Saturday(s.Region);
        var away = new TeamMatch.MatchData("TC Auswärts", false, At(s.Region, saturday, 9, 17).From, null, [], null, 6, null, "Hauptstraße 1", null);
        var created = await SendAsync(Save(s, away));
        await SendAsync(new AnswerTeamMatch(TestDataSeed.ClubId, s.PlayerUser, s.Team.Id, created.Match!.Id, s.Player, SharedAnswer.Yes));
        await QueryAsync(async ctx =>
        {
            (await ctx.TeamMatches.SingleAsync()).MarkAvailabilityReminderSent(DateTimeOffset.UtcNow);
            await ctx.SaveChangesAsync();
            return 0;
        });
        notifier.ClearReceivedCalls();

        await SendAsync(Save(s, away with { StartsAt = At(s.Region, saturday.AddDays(1), 9, 17).From }, matchId: created.Match.Id));

        await notifier.Received(1).MatchChanged(created.Match.Id, TestDataSeed.AdminId, Arg.Any<CancellationToken>());
        var match = await QueryAsync(ctx => ctx.TeamMatches.Include(m => m.Availabilities).SingleAsync());
        match.Availabilities.Should().BeEmpty("the answers were for the old day");
        match.AvailabilityReminderSentAt.Should().BeNull();
    }

    [Fact]
    public async Task SaveTeamMatch_AnotherHourOnTheSameDay_KeepsTheAnswers()
    {
        var s = await Arrange();
        var saturday = Saturday(s.Region);
        var created = await SendAsync(Save(s, Home(s, At(s.Region, saturday, 9, 17))));
        await SendAsync(new AnswerTeamMatch(TestDataSeed.ClubId, s.PlayerUser, s.Team.Id, created.Match!.Id, s.Player, SharedAnswer.Yes));

        await SendAsync(Save(s, Home(s, At(s.Region, saturday, 10, 18)), matchId: created.Match.Id));

        (await QueryAsync(ctx => ctx.TeamMatches.Include(m => m.Availabilities).SingleAsync())).Availabilities.Should().ContainSingle();
    }

    [Fact]
    public async Task SaveTeamMatch_OnlyTheTexts_KeepsTheBookings_WithoutAPush()
    {
        var s = await Arrange();
        var data = Home(s, At(s.Region, Saturday(s.Region), 9, 17));
        var created = await SendAsync(Save(s, data));
        var before = await QueryAsync(ctx => ctx.Bookings.Where(b => b.TeamMatchId == created.Match!.Id).Select(b => b.Id).ToListAsync());
        notifier.ClearReceivedCalls();

        await SendAsync(Save(s, data with { Opponent = "UTC Anders", Comment = "Treffpunkt 8:30" }, matchId: created.Match!.Id));

        (await QueryAsync(ctx => ctx.Bookings.Where(b => b.TeamMatchId == created.Match.Id).Select(b => b.Id).ToListAsync())).Should().BeEquivalentTo(before);
        (await QueryAsync(ctx => ctx.TeamMatches.SingleAsync())).Opponent.Should().Be("UTC Anders");
        notifier.ReceivedCalls().Should().BeEmpty();
    }

    [Fact]
    public async Task CancelTeamMatch_FreesTheCourts()
    {
        var s = await Arrange();
        var created = await SendAsync(Save(s, Home(s, At(s.Region, Saturday(s.Region), 9, 17))));

        await SendAsync(new CancelTeamMatch(TestDataSeed.ClubId, TestDataSeed.AdminId, s.Team.Id, created.Match!.Id));

        (await QueryAsync(ctx => ctx.TeamMatches.CountAsync())).Should().Be(0);
        (await QueryAsync(ctx => ctx.Bookings.CountAsync(b => b.TeamId == s.Team.Id))).Should().Be(0);
        await notifier.Received(1).MatchCancelled(created.Match.Id, TestDataSeed.AdminId, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task CancelTeamMatch_AMatchThatStarted_Throws()
    {
        var s = await Arrange();
        var matchId = await AddRunningMatch(s);

        var act = () => SendAsync(new CancelTeamMatch(TestDataSeed.ClubId, TestDataSeed.AdminId, s.Team.Id, matchId));

        (await act.Should().ThrowAsync<PreconditionException>()).Which.ErrorCode.Should().Be(nameof(TeamMatchErrorCode.TeamMatchStarted));
    }

    [Fact]
    public async Task DeleteTeam_CancelsTheUpcomingMatches()
    {
        var s = await Arrange();
        await SendAsync(Save(s, Home(s, At(s.Region, Saturday(s.Region), 9, 17))));

        var unconfirmed = () => SendAsync(new DeleteTeam(TestDataSeed.ClubId, TestDataSeed.AdminId, s.Team.Id, false));
        (await unconfirmed.Should().ThrowAsync<PreconditionException>()).Which.ErrorDetails.Should().Equal("0", "1");

        var result = await SendAsync(new DeleteTeam(TestDataSeed.ClubId, TestDataSeed.AdminId, s.Team.Id, true));

        result.MatchesCancelled.Should().Be(1);
        (await QueryAsync(ctx => ctx.Bookings.CountAsync())).Should().Be(0);
    }

    [Fact]
    public async Task MatchCourts_AreNotPractice_AndDoNotUseThePracticeTime()
    {
        var s = await Arrange();
        var saturday = Saturday(s.Region);
        await SendAsync(Save(s, Home(s, At(s.Region, saturday, 9, 17))));

        (await QueryAsync(ctx => TeamPracticeRules.MinutesInWeek(ctx, s.Region, s.Team.Id, saturday, CancellationToken.None))).Should().Be(0);
        var mine = await SendAsync(new GetMyTeams(TestDataSeed.ClubId, s.PlayerUser));
        mine.Should().ContainSingle();
        mine[0].UpcomingPractices.Should().BeEmpty();
        mine[0].UpcomingMatches.Should().ContainSingle().Which.Opponent.Should().Be("TC Gegner");
        mine[0].UpcomingMatches[0].CanLead.Should().BeFalse();
    }

    // ---- Answers and lineup ----

    [Fact]
    public async Task AnswerTeamMatch_AMemberOfTheTeam_SaysTheyCanPlay_AndCanChangeIt()
    {
        var s = await Arrange();
        var created = await SendAsync(Save(s, Home(s, At(s.Region, Saturday(s.Region), 9, 17))));

        await SendAsync(new AnswerTeamMatch(TestDataSeed.ClubId, s.PlayerUser, s.Team.Id, created.Match!.Id, s.Player, SharedAnswer.Yes));
        await SendAsync(new AnswerTeamMatch(TestDataSeed.ClubId, s.PlayerUser, s.Team.Id, created.Match.Id, s.Player, SharedAnswer.Maybe));

        var answer = await QueryAsync(ctx => ctx.TeamMatchAvailabilities.SingleAsync());
        answer.Answer.Should().Be(TeamMatchAnswer.Maybe);

        var captainView = (await SendAsync(new GetMyTeams(TestDataSeed.ClubId, s.CaptainUser)))[0].UpcomingMatches[0];
        captainView.AnswerCounts.Should().Be(new Bookennis.Shared.Controller.Teams.TeamMatchAnswerCountsDto(0, 1, 0, 1));
        var playerView = (await SendAsync(new GetMyTeams(TestDataSeed.ClubId, s.PlayerUser)))[0].UpcomingMatches[0];
        playerView.MyAnswers.Should().ContainSingle().Which.Answer.Should().Be(SharedAnswer.Maybe);
        playerView.AnswerCounts.Should().BeNull("only the captain and the managers see the counts");
    }

    [Fact]
    public async Task AnswerTeamMatch_ForSomebodyElse_AccessDenied()
    {
        var s = await Arrange();
        var created = await SendAsync(Save(s, Home(s, At(s.Region, Saturday(s.Region), 9, 17))));

        var act = () => SendAsync(new AnswerTeamMatch(TestDataSeed.ClubId, s.PlayerUser, s.Team.Id, created.Match!.Id, s.Captain, SharedAnswer.Yes));

        await act.Should().ThrowAsync<AccessDeniedException>();
    }

    [Fact]
    public async Task AnswerTeamMatch_AfterTheStart_Throws()
    {
        var s = await Arrange();
        var matchId = await AddRunningMatch(s);

        var act = () => SendAsync(new AnswerTeamMatch(TestDataSeed.ClubId, s.PlayerUser, s.Team.Id, matchId, s.Player, SharedAnswer.Yes));

        (await act.Should().ThrowAsync<PreconditionException>()).Which.ErrorCode.Should().Be(nameof(TeamMatch.ErrorCode.TeamMatchAnswersClosed));
    }

    [Fact]
    public async Task SetTeamMatchLineup_TheCaptain_PutsThePlayersOnTheCourts_AndPublishesIt()
    {
        var s = await Arrange();
        var created = await SendAsync(Save(s, Home(s, At(s.Region, Saturday(s.Region), 9, 17))));
        var (_, extra) = await QueryAsync(ctx => TeamSeed.AddMember(ctx, "extra", [MemberRole.User], s.SeasonId));

        var draft = await SendAsync(new SetTeamMatchLineup(TestDataSeed.ClubId, s.CaptainUser, s.Team.Id, created.Match!.Id, [s.Captain, s.Player], [extra], false));
        draft.LineupPublishedAt.Should().BeNull();
        await notifier.DidNotReceive().LineupPublished(Arg.Any<int>(), Arg.Any<int>(), Arg.Any<CancellationToken>());
        var playerBefore = (await SendAsync(new GetMyTeams(TestDataSeed.ClubId, s.PlayerUser)))[0].UpcomingMatches[0];
        playerBefore.Lineup.Should().BeEmpty("the team sees the lineup once it is published");

        var published = await SendAsync(new SetTeamMatchLineup(TestDataSeed.ClubId, s.CaptainUser, s.Team.Id, created.Match.Id, [s.Captain, s.Player], [extra], true));

        published.LineupPublishedAt.Should().NotBeNull();
        published.Lineup.Should().HaveCount(3);
        published.Lineup.Where(p => !p.IsSubstitute).Select(p => p.CourtName).Should().Equal("Court 1", "Court 2");
        var players = await QueryAsync(ctx => ctx.Bookings.Where(b => b.TeamMatchId == created.Match.Id).OrderBy(b => b.CourtId).Select(b => b.Players.Select(p => p.MemberId).ToList()).ToListAsync());
        players.Should().BeEquivalentTo(new[] { new[] { s.Captain }, new[] { s.Player } }, o => o.WithStrictOrdering());
        await notifier.Received(1).LineupPublished(created.Match.Id, s.CaptainUser, Arg.Any<CancellationToken>());
        (await SendAsync(new GetMyTeams(TestDataSeed.ClubId, s.PlayerUser)))[0].UpcomingMatches[0].Lineup.Should().HaveCount(3);
    }

    [Fact]
    public async Task SetTeamMatchLineup_MorePlayersThanTheMatchNeeds_Throws()
    {
        var s = await Arrange();
        var created = await SendAsync(Save(s, Home(s, At(s.Region, Saturday(s.Region), 9, 17), lineupSize: 1)));

        var act = () => SendAsync(new SetTeamMatchLineup(TestDataSeed.ClubId, s.CaptainUser, s.Team.Id, created.Match!.Id, [s.Captain, s.Player], [], false));

        (await act.Should().ThrowAsync<PreconditionException>()).Which.ErrorCode.Should().Be(nameof(TeamMatch.ErrorCode.TeamMatchLineupTooLarge));
    }

    [Fact]
    public async Task SetTeamMatchLineup_APlayerOfTheTeam_AccessDenied()
    {
        var s = await Arrange();
        var created = await SendAsync(Save(s, Home(s, At(s.Region, Saturday(s.Region), 9, 17))));

        var act = () => SendAsync(new SetTeamMatchLineup(TestDataSeed.ClubId, s.PlayerUser, s.Team.Id, created.Match!.Id, [s.Player], [], true));

        await act.Should().ThrowAsync<AccessDeniedException>();
    }

    // ---- We're done ----

    [Fact]
    public async Task EndTeamMatchEarly_OneCourt_FreesItFromTheNextSlot()
    {
        var s = await Arrange();
        var matchId = await AddRunningMatch(s);
        var expectedEnd = TeamMatchPlayRules.NextSlot(s.Region, DateTimeOffset.UtcNow);

        var result = await SendAsync(new EndTeamMatchEarly(TestDataSeed.ClubId, s.CaptainUser, s.Team.Id, matchId, [TestDataSeed.Court1Id]));

        var bookings = await QueryAsync(ctx => ctx.Bookings.Where(b => b.TeamMatchId == matchId).ToDictionaryAsync(b => b.CourtId, b => b.Interval.To));
        bookings[TestDataSeed.Court1Id].Should().BeCloseTo(expectedEnd, TimeSpan.FromMinutes(30));
        bookings[TestDataSeed.Court1Id].Should().BeAfter(DateTimeOffset.UtcNow.AddSeconds(-1));
        bookings[TestDataSeed.Court2Id].Should().BeAfter(DateTimeOffset.UtcNow.AddHours(2), "the other court still plays");
        result.EndsAt.Should().Be(bookings[TestDataSeed.Court2Id]);

        await SendAsync(new EndTeamMatchEarly(TestDataSeed.ClubId, s.CaptainUser, s.Team.Id, matchId, []));
        (await QueryAsync(ctx => ctx.TeamMatches.SingleAsync())).EndsAt.Should().BeBefore(DateTimeOffset.UtcNow.AddMinutes(31));
    }

    [Fact]
    public async Task EndTeamMatchEarly_AMatchThatDidNotStart_Throws()
    {
        var s = await Arrange();
        var created = await SendAsync(Save(s, Home(s, At(s.Region, Saturday(s.Region), 9, 17))));

        var act = () => SendAsync(new EndTeamMatchEarly(TestDataSeed.ClubId, s.CaptainUser, s.Team.Id, created.Match!.Id, []));

        (await act.Should().ThrowAsync<PreconditionException>()).Which.ErrorCode.Should().Be(nameof(TeamMatch.ErrorCode.TeamMatchNotRunning));
    }

    [Theory]
    [InlineData(15, 20, 15, 30)]
    [InlineData(15, 30, 15, 30)]
    [InlineData(15, 31, 16, 0)]
    [InlineData(23, 45, 24, 0)]
    public async Task NextSlot_RoundsUpToTheNextHalfHourOfTheClub(int hour, int minute, int expectedHour, int expectedMinute)
    {
        var region = await QueryAsync(ctx => ctx.GetClubRegion(TestDataSeed.ClubId, CancellationToken.None));
        var date = new DateOnly(2026, 6, 6);
        var now = region.At(date, new TimeOnly(hour, minute));

        var next = TeamMatchPlayRules.NextSlot(region, now);

        next.Should().Be(expectedHour == 24 ? region.StartOfDay(date.AddDays(1)) : region.At(date, new TimeOnly(expectedHour, expectedMinute)));
    }

    // ---- Overview and reminders ----

    [Fact]
    public async Task GetClubTeamMatches_ListsTheMatchesOfTheWeek_WithoutNamesForMembersWhoAreNotActive()
    {
        var s = await Arrange();
        var saturday = Saturday(s.Region);
        var created = await SendAsync(Save(s, Home(s, At(s.Region, saturday, 9, 17))));
        await SendAsync(new SetTeamMatchLineup(TestDataSeed.ClubId, s.CaptainUser, s.Team.Id, created.Match!.Id, [s.Captain], [], true));

        var withNames = await SendAsync(new GetClubTeamMatches(TestDataSeed.ClubId, s.PlayerUser, saturday.AddDays(-5), saturday.AddDays(1), true));
        var withoutNames = await SendAsync(new GetClubTeamMatches(TestDataSeed.ClubId, s.PlayerUser, saturday.AddDays(-5), saturday.AddDays(1), false));
        var otherWeek = await SendAsync(new GetClubTeamMatches(TestDataSeed.ClubId, s.PlayerUser, saturday.AddDays(1), saturday.AddDays(7), true));

        withNames.Should().ContainSingle().Which.Lineup.Should().ContainSingle();
        withoutNames.Should().ContainSingle().Which.Lineup.Should().BeEmpty();
        otherWeek.Should().BeEmpty();
    }

    [Fact]
    public async Task GetClubTeamMatch_OneMatchAsTheOverviewShowsIt_NothingForAnotherClub()
    {
        var s = await Arrange();
        var saturday = Saturday(s.Region);
        var created = await SendAsync(Save(s, Home(s, At(s.Region, saturday, 9, 17))));
        await SendAsync(new SetTeamMatchLineup(TestDataSeed.ClubId, s.CaptainUser, s.Team.Id, created.Match!.Id, [s.Captain], [], true));

        var withNames = await SendAsync(new GetClubTeamMatch(TestDataSeed.ClubId, s.PlayerUser, created.Match.Id, true));
        var withoutNames = await SendAsync(new GetClubTeamMatch(TestDataSeed.ClubId, s.PlayerUser, created.Match.Id, false));
        var otherClub = await SendAsync(new GetClubTeamMatch(TestDataSeed.ClubId + 1000, s.PlayerUser, created.Match.Id, true));

        withNames!.Opponent.Should().Be(created.Match.Opponent);
        withNames.Lineup.Should().ContainSingle();
        withNames.CanManage.Should().BeFalse();
        // The short name the planner shows, the name when a court has none
        withNames.Courts.Should().NotBeEmpty().And.OnlyContain(c => c.Alias.Length > 0);
        withoutNames!.Lineup.Should().BeEmpty();
        otherClub.Should().BeNull();
    }

    [Fact]
    public async Task SendTeamMatchReminders_RemindsOnce_MatchesPlannedEarlier()
    {
        var s = await Arrange();
        var created = await SendAsync(Save(s, Home(s, At(s.Region, TeamSeed.Today.AddDays(3), 9, 17))));
        // Planned two weeks ago
        await QueryAsync(async ctx =>
        {
            var match = await ctx.TeamMatches.SingleAsync();
            match.Metadata.Created = DateTime.UtcNow.AddDays(-14);
            await ctx.SaveChangesAsync();
            return 0;
        });

        await SendAsync(new SendTeamMatchReminders());
        await SendAsync(new SendTeamMatchReminders());

        await notifier.Received(1).AnswerReminder(created.Match!.Id, Arg.Any<CancellationToken>());
    }
}

using Bookennis.Api.Business.Clubs;
using Bookennis.Api.Business.Teams;
using Bookennis.Api.Infrastructure.Exceptions;
using Bookennis.Api.Tests.TestUtils;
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

namespace Bookennis.Api.Tests.Business.Teams;

public class TeamPracticeHandlerTests : TestBase
{
    private readonly ITeamPracticePushNotifier notifier;

    public TeamPracticeHandlerTests(TestFixture fixture) : base(fixture)
    {
        TeamSeed.UseRealBookingRules(GetInstance<IBookingDomainService>());
        notifier = GetInstance<ITeamPracticePushNotifier>();
        notifier.ClearSubstitute();
    }

    private sealed record Setup(int SeasonId, int PlayModeId, Team Team, int CaptainUser, int Captain, int PlayerUser, int Player, ClubRegion Region);

    /// <summary>A team with a captain and a player, practice time of 4 hours a week for 8 weeks on court 1, not in prime time.</summary>
    private async Task<Setup> Arrange(int minutesPerWeek = 240, int[]? courts = null)
    {
        var season = await QueryAsync(TeamSeed.AddActiveSeason);
        var playModeId = await QueryAsync(TeamSeed.AddPracticePlayMode);
        var (captainUser, captain) = await QueryAsync(ctx => TeamSeed.AddMember(ctx, "captain", [MemberRole.User], season.Id));
        var (playerUser, player) = await QueryAsync(ctx => TeamSeed.AddMember(ctx, "player", [MemberRole.User], season.Id));
        var team = await QueryAsync(async ctx =>
        {
            var team = await TeamSeed.AddTeam(ctx, season.Id, "Herren 1", members: [captain, player], captain: captain);
            team.SetPracticeWindows([new PracticeWindowData(TeamSeed.Today, TeamSeed.Today.AddDays(56), minutesPerWeek, playModeId, true, courts ?? [TestDataSeed.Court1Id])], season.Period.From, season.Period.To);
            await ctx.SaveChangesAsync();
            return team;
        });
        var region = await QueryAsync(ctx => ctx.GetClubRegion(TestDataSeed.ClubId, CancellationToken.None));
        return new Setup(season.Id, playModeId, team, captainUser, captain, playerUser, player, region);
    }

    /// <summary>The first day of the next full calendar week of the club, a few days ahead.</summary>
    private static DateOnly NextWeekStart(ClubRegion region) => region.StartOfWeek(TeamSeed.Today.AddDays(7));

    private static DateTimeOffsetInterval At(ClubRegion region, DateOnly date, int fromHour, int toHour)
        => new(region.At(date, new TimeOnly(fromHour, 0)).ToUniversalTime(), region.At(date, new TimeOnly(toHour, 0)).ToUniversalTime());

    private BookTeamPractice Book(Setup s, DateTimeOffsetInterval interval, int? userId = null, DateOnly? until = null, int courtId = TestDataSeed.Court1Id, bool dryRun = false, int[]? courts = null)
        => new(TestDataSeed.ClubId, userId ?? s.CaptainUser, s.Team.Id, courts ?? [courtId], interval, until, [s.Captain], dryRun);

    [Fact]
    public async Task BookTeamPractice_TheCaptain_BooksAPracticeOfTheTeam_AndTellsTheTeam()
    {
        var s = await Arrange();
        var monday = NextWeekStart(s.Region);

        var result = await SendAsync(Book(s, At(s.Region, monday, 10, 12)));

        result.BookingIds.Should().ContainSingle();
        result.Skipped.Should().BeEmpty();
        var booking = await QueryAsync(ctx => ctx.Bookings.Include(b => b.Players).SingleAsync(b => b.Id == result.BookingIds[0]));
        booking.TeamId.Should().Be(s.Team.Id);
        booking.PlayModeId.Should().Be(s.PlayModeId, "the practice is booked with the play mode of the practice window");
        booking.Players.Select(p => p.MemberId).Should().Equal(s.Captain);
        await notifier.Received(1).PracticesBooked(s.Team.Id, Arg.Is<IReadOnlyCollection<int>>(ids => ids.SequenceEqual(result.BookingIds)), s.CaptainUser, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task BookTeamPractice_AMemberWhoIsNotCaptain_AccessDenied()
    {
        var s = await Arrange();

        var act = () => SendAsync(Book(s, At(s.Region, NextWeekStart(s.Region), 10, 12), userId: s.PlayerUser));

        await act.Should().ThrowAsync<AccessDeniedException>();
        (await QueryAsync(ctx => ctx.Bookings.CountAsync())).Should().Be(0);
    }

    [Fact]
    public async Task BookTeamPractice_TheAdmin_BooksForTheTeamWithoutBeingCaptain()
    {
        var s = await Arrange();

        var result = await SendAsync(Book(s, At(s.Region, NextWeekStart(s.Region), 10, 12), userId: TestDataSeed.AdminId));

        result.BookingIds.Should().ContainSingle();
    }

    [Fact]
    public async Task BookTeamPractice_TheMinutesOfTheWeekAreUsedUp_Throws()
    {
        var s = await Arrange(minutesPerWeek: 240);
        var monday = NextWeekStart(s.Region);
        await SendAsync(Book(s, At(s.Region, monday, 10, 12)));
        await SendAsync(Book(s, At(s.Region, monday.AddDays(1), 10, 12)));

        var act = () => SendAsync(Book(s, At(s.Region, monday.AddDays(2), 10, 11)));

        var exception = (await act.Should().ThrowAsync<PreconditionException>()).Which;
        exception.ErrorCode.Should().Be(nameof(Team.ErrorCode.TeamPracticeBudgetExceeded));
        exception.ErrorDetails.Should().Equal("0", "240");

        // The next week has its own 4 hours
        (await SendAsync(Book(s, At(s.Region, monday.AddDays(7), 10, 12)))).BookingIds.Should().ContainSingle();
    }

    [Fact]
    public async Task BookTeamPractice_RulesOfThePracticeTime_CourtAndPrimeTime()
    {
        var s = await Arrange();
        var monday = NextWeekStart(s.Region);

        var court = () => SendAsync(Book(s, At(s.Region, monday, 10, 12), courtId: TestDataSeed.Court2Id));
        (await court.Should().ThrowAsync<PreconditionException>()).Which.ErrorCode.Should().Be(nameof(Team.ErrorCode.TeamPracticeCourtNotAllowed));

        // Prime time of the test club: 18-20 on weekdays
        var primeTime = () => SendAsync(Book(s, At(s.Region, monday, 17, 19)));
        (await primeTime.Should().ThrowAsync<PreconditionException>()).Which.ErrorCode.Should().Be(nameof(Team.ErrorCode.TeamPracticeInPrimeTime));

        var outside = () => SendAsync(Book(s, At(s.Region, TeamSeed.Today.AddDays(70), 10, 12)));
        (await outside.Should().ThrowAsync<PreconditionException>()).Which.ErrorCode.Should().Be(nameof(Team.ErrorCode.TeamPracticeOutsideWindow));
    }

    [Fact]
    public async Task BookTeamPractice_TheNormalBookingRulesStillHold()
    {
        var s = await Arrange();
        var monday = NextWeekStart(s.Region);
        await QueryAsync(async ctx =>
        {
            var playModeId = ctx.PlayModes.First(p => p.Name == "Single").Id;
            ctx.Add(new Booking(TestDataSeed.ClubId, TestDataSeed.Court1Id, playModeId, At(s.Region, monday, 11, 12), s.Region.TimeZoneId, [TestDataSeed.Member2Id]));
            await ctx.SaveChangesAsync();
            return 0;
        });

        var occupied = () => SendAsync(Book(s, At(s.Region, monday, 10, 12)));

        (await occupied.Should().ThrowAsync<PreconditionException>()).Which.ErrorCode.Should().Be(nameof(BookingDomainService.ErrorCode.CourtOccupied));
    }

    [Fact]
    public async Task BookTeamPractice_Weekly_BooksWhatFitsAndListsTheRest()
    {
        var s = await Arrange(minutesPerWeek: 120);
        var monday = NextWeekStart(s.Region);
        // The second week is already used up by another practice
        await SendAsync(Book(s, At(s.Region, monday.AddDays(9), 10, 12)));
        notifier.ClearReceivedCalls();

        var result = await SendAsync(Book(s, At(s.Region, monday, 10, 12), until: monday.AddDays(21)));

        result.Dates.Should().Equal(monday, monday.AddDays(14), monday.AddDays(21));
        result.Skipped.Should().ContainSingle().Which.Should().BeEquivalentTo(new { Date = monday.AddDays(7), ErrorCode = nameof(Team.ErrorCode.TeamPracticeBudgetExceeded) });
        result.BookingIds.Should().HaveCount(3);
        await notifier.Received(1).PracticesBooked(s.Team.Id, Arg.Is<IReadOnlyCollection<int>>(ids => ids.Count == 3), s.CaptainUser, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task BookTeamPractice_SeveralCourtsAtOnce_CountAsCourtHours_AndEveryPlayerIsOnOneCourt()
    {
        var s = await Arrange(minutesPerWeek: 240, courts: [TestDataSeed.Court1Id, TestDataSeed.Court2Id]);
        var monday = NextWeekStart(s.Region);

        // Courts 1 and 2 at 10, court 2 at 11: three court hours, two hours for a player
        var parallel = await SendAsync(Book(s, At(s.Region, monday, 10, 11), courts: [TestDataSeed.Court1Id, TestDataSeed.Court2Id]));
        var later = await SendAsync(Book(s, At(s.Region, monday, 11, 12), courtId: TestDataSeed.Court2Id));
        parallel.BookingIds.Should().HaveCount(2);
        parallel.Dates.Should().Equal(monday);

        (await Players(parallel.BookingIds[0])).Should().Equal([s.Captain], "the players from the start go on the first court");
        (await Players(parallel.BookingIds[1])).Should().BeEmpty();

        // The fourth court hour is the last one of the week
        await SendAsync(Book(s, At(s.Region, monday.AddDays(1), 10, 11)));
        var overBudget = () => SendAsync(Book(s, At(s.Region, monday.AddDays(2), 10, 11)));
        (await overBudget.Should().ThrowAsync<PreconditionException>()).Which.ErrorCode.Should().Be(nameof(Team.ErrorCode.TeamPracticeBudgetExceeded));

        // "I'm in" for the practice at 10 puts the player on the court with the fewest players, once
        await SendAsync(new AnswerTeamPractice(TestDataSeed.ClubId, s.PlayerUser, s.Team.Id, parallel.BookingIds[0], s.Player, true));
        await SendAsync(new AnswerTeamPractice(TestDataSeed.ClubId, s.PlayerUser, s.Team.Id, parallel.BookingIds[1], s.Player, true));
        await SendAsync(new AnswerTeamPractice(TestDataSeed.ClubId, s.PlayerUser, s.Team.Id, later.BookingIds[0], s.Player, true));
        (await Players(parallel.BookingIds[1])).Should().Equal(s.Player);
        (await Players(parallel.BookingIds[0])).Should().Equal(s.Captain);
        var hours = await QueryAsync(ctx => ctx.BookingPlayers.Where(p => p.MemberId == s.Player).Select(p => new { p.Booking.Interval.From, p.Booking.Interval.To }).ToListAsync());
        hours.Sum(h => (h.To - h.From).TotalHours).Should().Be(2, "the statistics add up the bookings a player is in");

        // My teams shows the courts at the same time as one practice
        var team = (await SendAsync(new GetMyTeams(TestDataSeed.ClubId, s.PlayerUser))).Single();
        team.UpcomingPractices.Should().HaveCount(3);
        team.UpcomingPractices[0].Courts.Select(c => c.BookingId).Should().Equal(parallel.BookingIds);
        team.UpcomingPractices[0].Players.Select(p => p.MemberId).Should().BeEquivalentTo([s.Captain, s.Player]);

        // The captain records attendance for the whole practice; "I'm out" takes the player off every court
        await SendAsync(new SetTeamPracticePlayers(TestDataSeed.ClubId, s.CaptainUser, s.Team.Id, parallel.BookingIds[1], [s.Player]));
        (await Players(parallel.BookingIds[0])).Should().BeEmpty();
        (await Players(parallel.BookingIds[1])).Should().Equal(s.Player);
        await SendAsync(new AnswerTeamPractice(TestDataSeed.ClubId, s.PlayerUser, s.Team.Id, parallel.BookingIds[0], s.Player, false));
        (await Players(parallel.BookingIds[1])).Should().BeEmpty();

        // Cancelling cancels the practice on all its courts
        await SendAsync(new CancelTeamPractice(TestDataSeed.ClubId, s.CaptainUser, s.Team.Id, parallel.BookingIds[1]));
        (await QueryAsync(ctx => ctx.Bookings.Where(b => parallel.BookingIds.Contains(b.Id)).CountAsync())).Should().Be(0);
        (await QueryAsync(ctx => ctx.Bookings.AnyAsync(b => b.Id == later.BookingIds[0]))).Should().BeTrue();
    }

    [Fact]
    public async Task BookTeamPractice_IgnoresTheLimitsOfThePlayers_AndPracticeDoesNotUseThemUp()
    {
        var s = await Arrange();
        // The worst case: the practice play mode counts toward the limits, needs 4 players and allows one booking a season
        await QueryAsync(async ctx =>
        {
            var playMode = await ctx.PlayModes.SingleAsync(p => p.Id == s.PlayModeId);
            playMode.Update(playMode.AllowedRoles, playMode.Color, 4, true, playMode.Name, playMode.FixedDuration, playMode.CanOverbook, playMode.CommentAllowed, 1, playMode.AllowRecurring);
            await ctx.Database.ExecuteSqlRawAsync("""UPDATE "Clubs" SET "ConcurrentAllowedBookings" = 1""");
            await ctx.SaveChangesAsync();
            return 0;
        });
        var match = await QueryAsync(async ctx =>
        {
            var club = await ctx.Clubs.Include(c => c.PlayModes).SingleAsync(c => c.Id == TestDataSeed.ClubId);
            var playMode = club.AddPlayMode(new Bookennis.Domain.Clubs.Club.PlayModeDto([MemberRole.User], System.Drawing.Color.Red, null, true, "Match", null, false, false, null, false, true, true));
            await ctx.SaveChangesAsync();
            return playMode.Id;
        });
        var monday = NextWeekStart(s.Region);

        var practices = await SendAsync(Book(s, At(s.Region, monday, 10, 11), until: monday.AddDays(7)));
        await SendAsync(new AnswerTeamPractice(TestDataSeed.ClubId, s.PlayerUser, s.Team.Id, practices.BookingIds[0], s.Player, true));

        practices.BookingIds.Should().HaveCount(2, "one player instead of 4, the same week and the season limit don't matter for practice");
        foreach (var (user, member) in new[] { (s.CaptainUser, s.Captain), (s.PlayerUser, s.Player) })
        {
            // One booking a week is allowed: the practices they are in don't use it up
            var booked = await SendAsync(new Bookennis.Api.Business.Bookings.BookCourt(TestDataSeed.Court2Id, At(s.Region, monday.AddDays(2), member == s.Captain ? 10 : 12, member == s.Captain ? 11 : 13),
                TimeZoneInfo.Utc.Id, match, [member], Comment: null, user));
            booked.Should().NotBeNull();
        }
    }

    [Fact]
    public async Task EditBooking_ATeamPractice_IsChangedOnTheTeamPagesOnly()
    {
        var s = await Arrange();
        var monday = NextWeekStart(s.Region);
        var id = (await SendAsync(Book(s, At(s.Region, monday, 10, 11)))).BookingIds[0];

        var act = () => SendAsync(new Bookennis.Api.Business.Bookings.EditBooking(id, TestDataSeed.Court1Id, At(s.Region, monday, 11, 12), TimeZoneInfo.Utc.Id, s.PlayModeId, [s.Captain], null, TestDataSeed.AdminId));

        (await act.Should().ThrowAsync<PreconditionException>()).Which.ErrorCode.Should().Be(nameof(Bookennis.Api.Business.Bookings.EditBooking.ErrorCode.TeamPracticeCannotBeEdited));
    }

    [Fact]
    public async Task DeleteSeason_TeamsOfTheSeasonHaveUpcomingPractices_Throws()
    {
        var s = await Arrange();
        await SendAsync(Book(s, At(s.Region, NextWeekStart(s.Region), 10, 11)));

        var act = () => SendAsync(new DeleteSeason(s.SeasonId));

        (await act.Should().ThrowAsync<PreconditionException>()).Which.ErrorCode.Should().Be(nameof(DeleteSeason.ErrorCode.SeasonHasTeamPractices));
    }

    [Fact]
    public async Task BookTeamPractice_TheTeamPracticesAtThatTimeAlready_EvenIfThePlayModeMayOverbook()
    {
        var s = await Arrange();
        await QueryAsync(async ctx =>
        {
            var playMode = await ctx.PlayModes.SingleAsync(p => p.Id == s.PlayModeId);
            playMode.Update(playMode.AllowedRoles, playMode.Color, playMode.FixedPlayerCount, playMode.IsChargingBookingSubscription, playMode.Name,
                playMode.FixedDuration, canOverbook: true, playMode.CommentAllowed, playMode.MaxBookingsPerSeason, playMode.AllowRecurring,
                playMode.CountsInStatistics, playMode.CountsForRanking);
            await ctx.SaveChangesAsync();
            return 0;
        });
        var monday = NextWeekStart(s.Region);
        await SendAsync(Book(s, At(s.Region, monday, 10, 11)));

        var again = () => SendAsync(Book(s, At(s.Region, monday, 10, 11)));

        (await again.Should().ThrowAsync<PreconditionException>()).Which.ErrorCode.Should().Be(nameof(TeamPracticeErrorCode.TeamPracticeOverlaps));
    }

    [Fact]
    public async Task BookTeamPractice_DryRun_BooksNothing()
    {
        var s = await Arrange();
        var monday = NextWeekStart(s.Region);

        var result = await SendAsync(Book(s, At(s.Region, monday, 10, 12), until: monday.AddDays(7), dryRun: true));

        result.Dates.Should().HaveCount(2);
        result.BookingIds.Should().BeEmpty();
        (await QueryAsync(ctx => ctx.Bookings.CountAsync())).Should().Be(0);
        await notifier.DidNotReceiveWithAnyArgs().PracticesBooked(default, default!, default, default);
    }

    [Fact]
    public async Task AnswerTeamPractice_AMemberOfTheTeam_SaysImInAndImOut()
    {
        var s = await Arrange();
        var bookingId = (await SendAsync(Book(s, At(s.Region, NextWeekStart(s.Region), 10, 12)))).BookingIds[0];

        await SendAsync(new AnswerTeamPractice(TestDataSeed.ClubId, s.PlayerUser, s.Team.Id, bookingId, s.Player, true));
        (await Players(bookingId)).Should().BeEquivalentTo([s.Captain, s.Player]);

        await SendAsync(new AnswerTeamPractice(TestDataSeed.ClubId, s.PlayerUser, s.Team.Id, bookingId, s.Player, false));
        (await Players(bookingId)).Should().Equal(s.Captain);
    }

    [Fact]
    public async Task AnswerTeamPractice_ForSomebodyElse_OrNotInTheTeam_IsRefused()
    {
        var s = await Arrange();
        var bookingId = (await SendAsync(Book(s, At(s.Region, NextWeekStart(s.Region), 10, 12)))).BookingIds[0];
        var (outsiderUser, outsider) = await QueryAsync(ctx => TeamSeed.AddMember(ctx, "outsider", [MemberRole.User], s.SeasonId));

        await FluentActions.Awaiting(() => SendAsync(new AnswerTeamPractice(TestDataSeed.ClubId, s.PlayerUser, s.Team.Id, bookingId, s.Captain, false)))
            .Should().ThrowAsync<AccessDeniedException>();

        var notInTeam = () => SendAsync(new AnswerTeamPractice(TestDataSeed.ClubId, outsiderUser, s.Team.Id, bookingId, outsider, true));
        (await notInTeam.Should().ThrowAsync<PreconditionException>()).Which.ErrorCode.Should().Be(nameof(TeamPracticeErrorCode.NotInTeam));
    }

    [Fact]
    public async Task SetTeamPracticePlayers_TheCaptainAddsASparringPartner_AndRecordsAttendanceAfterwards()
    {
        var s = await Arrange();
        var (_, partner) = await QueryAsync(ctx => TeamSeed.AddMember(ctx, "partner", [MemberRole.User], s.SeasonId));
        var (_, notActive) = await QueryAsync(ctx => TeamSeed.AddMember(ctx, "notactive", [MemberRole.User]));
        var past = await QueryAsync(async ctx =>
        {
            var booking = new Booking(TestDataSeed.ClubId, TestDataSeed.Court1Id, s.PlayModeId, new DateTimeOffsetInterval(DateTimeOffset.UtcNow.AddDays(-2), DateTimeOffset.UtcNow.AddDays(-2).AddHours(2)), "UTC", [s.Captain]);
            booking.MarkAsTeamPractice(s.Team.Id);
            ctx.Add(booking);
            await ctx.SaveChangesAsync();
            return booking.Id;
        });

        await SendAsync(new SetTeamPracticePlayers(TestDataSeed.ClubId, s.CaptainUser, s.Team.Id, past, [s.Player, partner]));
        (await Players(past)).Should().BeEquivalentTo([s.Player, partner]);

        var inactive = () => SendAsync(new SetTeamPracticePlayers(TestDataSeed.ClubId, s.CaptainUser, s.Team.Id, past, [notActive]));
        (await inactive.Should().ThrowAsync<PreconditionException>()).Which.ErrorCode.Should().Be(nameof(TeamPracticeErrorCode.PracticePlayerNotActive));

        await FluentActions.Awaiting(() => SendAsync(new SetTeamPracticePlayers(TestDataSeed.ClubId, s.PlayerUser, s.Team.Id, past, [s.Player])))
            .Should().ThrowAsync<AccessDeniedException>();
    }

    [Fact]
    public async Task CancelTeamPractice_TheCaptain_RemovesIt_ButNotTheBookingOfAnotherTeam()
    {
        var s = await Arrange();
        var bookingId = (await SendAsync(Book(s, At(s.Region, NextWeekStart(s.Region), 10, 12)))).BookingIds[0];
        var otherTeam = await QueryAsync(ctx => TeamSeed.AddTeam(ctx, s.SeasonId, "Herren 2", members: [s.Captain], captain: s.Captain));

        var wrongTeam = () => SendAsync(new CancelTeamPractice(TestDataSeed.ClubId, s.CaptainUser, otherTeam.Id, bookingId));
        (await wrongTeam.Should().ThrowAsync<PreconditionException>()).Which.ErrorCode.Should().Be(nameof(TeamPracticeErrorCode.NotAPracticeOfTeam));

        await SendAsync(new CancelTeamPractice(TestDataSeed.ClubId, s.CaptainUser, s.Team.Id, bookingId));
        (await QueryAsync(ctx => ctx.Bookings.AnyAsync(b => b.Id == bookingId))).Should().BeFalse();
    }

    [Fact]
    public async Task GetMyTeams_ShowsTheTeamsOfTheMember_WithPracticesAndTheWeekForTheCaptain()
    {
        var s = await Arrange();
        var bookingId = (await SendAsync(Book(s, At(s.Region, NextWeekStart(s.Region), 10, 12)))).BookingIds[0];

        var player = await SendAsync(new GetMyTeams(TestDataSeed.ClubId, s.PlayerUser));
        var captain = await SendAsync(new GetMyTeams(TestDataSeed.ClubId, s.CaptainUser));
        var admin = await SendAsync(new GetMyTeams(TestDataSeed.ClubId, TestDataSeed.AdminId));

        var team = player.Should().ContainSingle().Subject;
        team.Name.Should().Be("Herren 1");
        team.CanBookPractice.Should().BeFalse();
        team.OwnMemberIds.Should().Equal(s.Player);
        team.Roster.Select(r => r.MemberId).Should().BeEquivalentTo([s.Captain, s.Player]);
        team.UpcomingPractices.Should().ContainSingle().Which.BookingId.Should().Be(bookingId);

        captain.Single().CanBookPractice.Should().BeTrue();
        captain.Single().ThisWeek!.MinutesPerWeek.Should().Be(240);
        admin.Should().BeEmpty("the admin is in no team; they manage teams on the teams page");

        var one = await SendAsync(new GetMyTeams(TestDataSeed.ClubId, TestDataSeed.AdminId, s.Team.Id));
        one.Single().CanBookPractice.Should().BeTrue();
    }

    [Fact]
    public async Task GetMyTeams_OneTeam_NotForMembersOutsideIt()
    {
        var s = await Arrange();
        var (outsiderUser, _) = await QueryAsync(ctx => TeamSeed.AddMember(ctx, "outsider", [MemberRole.User], s.SeasonId));

        await FluentActions.Awaiting(() => SendAsync(new GetMyTeams(TestDataSeed.ClubId, outsiderUser, s.Team.Id))).Should().ThrowAsync<AccessDeniedException>();
    }

    /// <summary>The practice play mode counts toward the limits (the worst case), the club allows one booking a week, and a play mode for a weekly series.</summary>
    private async Task<int> PracticeCountsTowardLimits_AndAddSeriesPlayMode(Setup s, int? maxPerSeason = null)
    {
        await QueryAsync(async ctx =>
        {
            var playMode = await ctx.PlayModes.SingleAsync(p => p.Id == s.PlayModeId);
            playMode.Update([MemberRole.User], playMode.Color, null, true, playMode.Name, null, false, false, maxPerSeason, true);
            await ctx.Database.ExecuteSqlRawAsync("""UPDATE "Clubs" SET "ConcurrentAllowedBookings" = 1""");
            await ctx.SaveChangesAsync();
            return 0;
        });
        return await QueryAsync(async ctx =>
        {
            var club = await ctx.Clubs.Include(c => c.PlayModes).SingleAsync(c => c.Id == TestDataSeed.ClubId);
            var playMode = club.AddPlayMode(new Bookennis.Domain.Clubs.Club.PlayModeDto([MemberRole.User], System.Drawing.Color.Red, null, true, "Weekly", null, false, false, null, true, true, true));
            await ctx.SaveChangesAsync();
            return playMode.Id;
        });
    }

    [Fact]
    public async Task BookRecurringCourt_TheTeamPracticeOfThePlayer_DoesNotUseUpTheLimits()
    {
        var s = await Arrange();
        var weekly = await PracticeCountsTowardLimits_AndAddSeriesPlayMode(s);
        var monday = NextWeekStart(s.Region);
        await SendAsync(Book(s, At(s.Region, monday, 10, 11)));

        // One booking a week, and the same time as the practice on another court: the practice must not count (as for a single booking)
        var series = await SendAsync(new Bookennis.Api.Business.Bookings.BookRecurringCourt(
            TestDataSeed.Court2Id, At(s.Region, monday, 10, 11), null, weekly, [s.Captain], 1, monday.AddDays(14), null, s.CaptainUser));

        series.Id.Should().BePositive();
    }

    [Fact]
    public async Task GetMyPlayModeQuotas_TeamPracticeIsNotCounted()
    {
        var s = await Arrange();
        await PracticeCountsTowardLimits_AndAddSeriesPlayMode(s, maxPerSeason: 5);
        await SendAsync(Book(s, At(s.Region, NextWeekStart(s.Region), 10, 11), until: NextWeekStart(s.Region).AddDays(7)));

        var quotas = await SendAsync(new Bookennis.Api.Business.Bookings.GetMyPlayModeQuotas(s.CaptainUser, TestDataSeed.ClubId));

        quotas.Should().ContainSingle(q => q.PlayModeName == "Team practice").Which.UsedBookings.Should().Be(0);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task MinutesInWeek_TheWeekOfTheClub_InLocalTime_AcrossDaylightSavingTime(bool springForward)
    {
        // The next week of the club (Vienna) whose Sunday changes the clock
        var region = ClubRegion.Default(TestDataSeed.ClubId);
        var sunday = Enumerable.Range(1, 400).Select(d => TeamSeed.Today.AddDays(d))
            .First(d => d.DayOfWeek == DayOfWeek.Sunday
                        && region.TimeZone.GetUtcOffset(region.StartOfDay(d)) != region.TimeZone.GetUtcOffset(region.StartOfDay(d.AddDays(1)))
                        && region.TimeZone.GetUtcOffset(region.StartOfDay(d)) < region.TimeZone.GetUtcOffset(region.StartOfDay(d.AddDays(1))) == springForward);
        var s = await Arrange();

        // Sunday 22:00-23:30 is the end of the week, Monday 00:00-00:30 the start of the next one (local wall-clock time)
        await QueryAsync(async ctx =>
        {
            foreach (var (date, from, to) in new[] { (sunday, new TimeOnly(22, 0), new TimeOnly(23, 30)), (sunday.AddDays(1), new TimeOnly(0, 0), new TimeOnly(0, 30)) })
            {
                var booking = new Booking(TestDataSeed.ClubId, TestDataSeed.Court1Id, s.PlayModeId,
                    new DateTimeOffsetInterval(region.At(date, from).ToUniversalTime(), region.At(date, to).ToUniversalTime()), region.TimeZoneId);
                booking.MarkAsTeamPractice(s.Team.Id);
                ctx.Add(booking);
            }

            await ctx.SaveChangesAsync();
            return 0;
        });

        (await QueryAsync(ctx => TeamPracticeRules.MinutesInWeek(ctx, region, s.Team.Id, sunday, CancellationToken.None))).Should().Be(90);
        (await QueryAsync(ctx => TeamPracticeRules.MinutesInWeek(ctx, region, s.Team.Id, sunday.AddDays(1), CancellationToken.None))).Should().Be(30);
    }

    [Fact]
    public void IntersectsPrimeTime_APracticeEndingAtMidnight_RunsToTheEndOfItsDay()
    {
        var settings = new Bookennis.Domain.Clubs.PrimeTimeSettings(true, new TimeOnlyInterval(new TimeOnly(21, 0), new TimeOnly(23, 0)), Enum.GetValues<DayOfWeek>(), false, false, 18);
        var day = new DateTime(2027, 1, 4);

        TeamPracticeRules.IntersectsPrimeTime(settings, day.AddHours(22), day.AddDays(1)).Should().BeTrue("22:00-24:00 touches prime time 21-23");
        TeamPracticeRules.IntersectsPrimeTime(settings, day.AddHours(23), day.AddDays(1)).Should().BeFalse("23:00-24:00 is after prime time");
        TeamPracticeRules.IntersectsPrimeTime(settings, day.AddHours(19), day.AddHours(21)).Should().BeFalse();
    }

    [Fact]
    public async Task TheCaptainLeavesTheTeam_NoLongerBooksOrCancelsItsPractice()
    {
        var s = await Arrange();
        var bookingId = (await SendAsync(Book(s, At(s.Region, NextWeekStart(s.Region), 10, 11)))).BookingIds[0];

        await SendAsync(new RemoveTeamMember(TestDataSeed.ClubId, TestDataSeed.AdminId, s.Team.Id, s.Captain));

        await FluentActions.Awaiting(() => SendAsync(Book(s, At(s.Region, NextWeekStart(s.Region).AddDays(1), 10, 11)))).Should().ThrowAsync<AccessDeniedException>();
        await FluentActions.Awaiting(() => SendAsync(new CancelTeamPractice(TestDataSeed.ClubId, s.CaptainUser, s.Team.Id, bookingId))).Should().ThrowAsync<AccessDeniedException>();
        await FluentActions.Awaiting(() => SendAsync(new SetTeamPracticePlayers(TestDataSeed.ClubId, s.CaptainUser, s.Team.Id, bookingId, []))).Should().ThrowAsync<AccessDeniedException>();
    }

    [Fact]
    public async Task AnswerTeamPractice_ThePracticeIsOver_IsRefused()
    {
        var s = await Arrange();
        var past = await QueryAsync(async ctx =>
        {
            var start = DateTimeOffset.UtcNow.AddHours(-3);
            var booking = new Booking(TestDataSeed.ClubId, TestDataSeed.Court1Id, s.PlayModeId, new DateTimeOffsetInterval(start, start.AddHours(1)), s.Region.TimeZoneId, [s.Captain]);
            booking.MarkAsTeamPractice(s.Team.Id);
            ctx.Add(booking);
            await ctx.SaveChangesAsync();
            return booking.Id;
        });

        var act = () => SendAsync(new AnswerTeamPractice(TestDataSeed.ClubId, s.PlayerUser, s.Team.Id, past, s.Player, true));

        (await act.Should().ThrowAsync<PreconditionException>()).Which.ErrorCode.Should().Be(nameof(TeamPracticeErrorCode.TeamPracticeOver));
        (await Players(past)).Should().Equal(s.Captain);
    }

    private Task<List<int>> Players(int bookingId)
        => QueryAsync(ctx => ctx.BookingPlayers.Where(p => p.BookingEntryId == bookingId).Select(p => p.MemberId).ToListAsync());
}

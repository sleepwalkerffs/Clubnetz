using Bookennis.Api.Business.Bookings;
using Bookennis.Api.Tests.TestUtils;
using Bookennis.Domain.Bookings;
using Bookennis.Domain.Clubs;
using Bookennis.Global.Intervals;
using FluentAssertions;
using Xunit;

namespace Bookennis.Api.Tests.Business.Bookings;

/// <summary>The play mode quotas on My Club: a booking limit, the basis, so they come without the module Statistics.</summary>
public class GetMyPlayModeQuotasTests(TestFixture fixture) : TestBase(fixture)
{
    [Fact]
    public async Task CountsTheBookingsOfTheActiveSeason_WithoutAnyModule()
    {
        var userId = await QueryAsync(async ctx =>
        {
            var club = ctx.TestData().Club;
            var member = ctx.TestData().Member1;
            var playMode = club.PlayModes[0];
            playMode.Update(playMode.AllowedRoles, playMode.Color, playMode.FixedPlayerCount, playMode.IsChargingBookingSubscription, playMode.Name,
                playMode.FixedDuration, playMode.CanOverbook, playMode.CommentAllowed, 3, playMode.AllowRecurring);

            var now = DateTimeOffset.UtcNow;
            var today = DateOnly.FromDateTime(now.UtcDateTime);
            ctx.Add(new Season(club.Id, new DateOnlyInterval(today.AddDays(-30), today.AddDays(60))));

            // Two bookings in the season, one before it
            foreach (var start in new[] { now.AddDays(-2), now.AddDays(3), now.AddDays(-60) })
                ctx.Add(new Booking(club.Id, ctx.TestData().Court1.Id, playMode.Id, new DateTimeOffsetInterval(start, start.AddHours(1)), TimeZoneInfo.Utc.Id, [member.Id]));
            await ctx.SaveChangesAsync();

            // A team practice in the season doesn't count toward the limit, so it isn't used either
            var team = new Domain.Teams.Team(club.Id, ctx.Seasons.Single(s => s.ClubId == club.Id).Id, "Team", Domain.Courts.Sport.Tennis, false, 0);
            ctx.Add(team);
            await ctx.SaveChangesAsync();
            var practice = new Booking(club.Id, ctx.TestData().Court1.Id, playMode.Id, new DateTimeOffsetInterval(now.AddDays(5), now.AddDays(5).AddHours(1)), TimeZoneInfo.Utc.Id, [member.Id]);
            practice.MarkAsTeamPractice(team.Id);
            ctx.Add(practice);
            await ctx.SaveChangesAsync();
            return member.UserId;
        });

        var quotas = await SendAsync(new GetMyPlayModeQuotas(userId, TestDataSeed.ClubId));

        var quota = quotas.Should().ContainSingle().Subject;
        quota.MaxBookingsPerSeason.Should().Be(3);
        quota.UsedBookings.Should().Be(2);
    }

    [Fact]
    public async Task TeamPractice_IsNotCounted()
    {
        // Like the booking limits (BookingContextBuilder): practice never uses up a member's quota, so it is not shown as used either
        var userId = await QueryAsync(async ctx =>
        {
            var club = ctx.TestData().Club;
            var member = ctx.TestData().Member1;
            var playMode = club.PlayModes[0];
            playMode.Update(playMode.AllowedRoles, playMode.Color, playMode.FixedPlayerCount, playMode.IsChargingBookingSubscription, playMode.Name,
                playMode.FixedDuration, playMode.CanOverbook, playMode.CommentAllowed, 3, playMode.AllowRecurring);

            var now = DateTimeOffset.UtcNow;
            var today = DateOnly.FromDateTime(now.UtcDateTime);
            var season = new Season(club.Id, new DateOnlyInterval(today.AddDays(-30), today.AddDays(60)));
            ctx.Add(season);
            await ctx.SaveChangesAsync();
            var team = new Bookennis.Domain.Teams.Team(club.Id, season.Id, "Men 1", Bookennis.Domain.Courts.Sport.Tennis, false, 0);
            ctx.Add(team);
            await ctx.SaveChangesAsync();

            ctx.Add(new Booking(club.Id, ctx.TestData().Court1.Id, playMode.Id, new DateTimeOffsetInterval(now.AddDays(-2), now.AddDays(-2).AddHours(1)), TimeZoneInfo.Utc.Id, [member.Id]));
            var practice = new Booking(club.Id, ctx.TestData().Court1.Id, playMode.Id, new DateTimeOffsetInterval(now.AddDays(-1), now.AddDays(-1).AddHours(1)), TimeZoneInfo.Utc.Id, [member.Id]);
            practice.MarkAsTeamPractice(team.Id);
            ctx.Add(practice);

            await ctx.SaveChangesAsync();
            return member.UserId;
        });

        var quotas = await SendAsync(new GetMyPlayModeQuotas(userId, TestDataSeed.ClubId));

        quotas.Should().ContainSingle().Which.UsedBookings.Should().Be(1);
    }

    [Fact]
    public async Task WithoutAnActiveSeason_IsEmpty()
    {
        var userId = await QueryAsync(ctx => Task.FromResult(ctx.TestData().Member1.UserId));

        (await SendAsync(new GetMyPlayModeQuotas(userId, TestDataSeed.ClubId))).Should().BeEmpty();
    }
}

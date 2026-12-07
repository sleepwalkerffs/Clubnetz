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
            return member.UserId;
        });

        var quotas = await SendAsync(new GetMyPlayModeQuotas(userId, TestDataSeed.ClubId));

        var quota = quotas.Should().ContainSingle().Subject;
        quota.MaxBookingsPerSeason.Should().Be(3);
        quota.UsedBookings.Should().Be(2);
    }

    [Fact]
    public async Task WithoutAnActiveSeason_IsEmpty()
    {
        var userId = await QueryAsync(ctx => Task.FromResult(ctx.TestData().Member1.UserId));

        (await SendAsync(new GetMyPlayModeQuotas(userId, TestDataSeed.ClubId))).Should().BeEmpty();
    }
}

using Bookennis.Api.Business.Bookings;
using Bookennis.Api.Tests.TestUtils;
using Bookennis.Domain.Billing;
using Bookennis.Domain.Bookings;
using Bookennis.Domain.Clubs;
using Bookennis.Domain.Members;

using Bookennis.Global.Intervals;
using FluentAssertions;
using Xunit;

namespace Bookennis.Api.Tests.Business.Bookings;

public class GetBookingTests(TestFixture fixture) : TestBase(fixture)
{
    [Fact]
    public async Task GetBooking_ReturnsCorrectBooking()
    {
        var (bookingId, courtId) = await QueryAsync(async ctx =>
        {
            var club = ctx.TestData().Club;
            var court = ctx.TestData().Court1;
            var member1 = ctx.TestData().Member1;
            var playMode = club.PlayModes[0];

            var from = DateTimeOffset.UtcNow.AddHours(1);
            var to = from.AddMinutes(90);
            var booking = new Booking(club.Id, court.Id, playMode.Id, new DateTimeOffsetInterval(from, to), TimeZoneInfo.Local.Id, [member1.Id], "Test comment");
            ctx.Add(booking);
            await ctx.SaveChangesAsync();
            return (booking.Id, court.Id);
        });

        var result = await SendAsync(new GetBooking(bookingId));

        result.BookingEntryId.Should().Be(bookingId);
        result.CourtId.Should().Be(courtId);
        result.Comment.Should().Be("Test comment");
        result.Players.Should().HaveCount(1);
    }

    [Fact]
    public async Task GetBooking_ShowsTheBadgeOfAPlayer_OnlyWithTheModuleStatistics()
    {
        var bookingId = await QueryAsync(async ctx =>
        {
            var club = ctx.TestData().Club;
            var member1 = ctx.TestData().Member1;
            var today = DateOnly.FromDateTime(DateTime.UtcNow);
            var season = new Season(club.Id, new DateOnlyInterval(today.AddDays(-10), today.AddDays(10)));
            ctx.Add(season);
            await ctx.SaveChangesAsync();

            var tier = new BadgeTier(club.Id, season.Id, 2, "Regular", "", 3, 1);
            ctx.Add(tier);
            await ctx.SaveChangesAsync();
            var badge = new MemberBadge(member1.Id, tier.Id, season.Id);
            ctx.Add(badge);
            await ctx.SaveChangesAsync();
            var settings = new MemberBadgeSettings(member1.Id);
            settings.SetDisplayBadge(badge.Id);
            ctx.Add(settings);

            var from = DateTimeOffset.UtcNow.AddHours(1);
            var booking = new Booking(club.Id, ctx.TestData().Court1.Id, club.PlayModes[0].Id, new DateTimeOffsetInterval(from, from.AddMinutes(60)), TimeZoneInfo.Local.Id, [member1.Id]);
            ctx.Add(booking);
            await ctx.SaveChangesAsync();
            return booking.Id;
        });

        // The test club has no modules
        (await SendAsync(new GetBooking(bookingId))).Players.Single().DisplayBadgeLevel.Should().BeNull();

        await QueryAsync(async ctx =>
        {
            ctx.Add(new ClubModuleGrant(TestDataSeed.ClubId, ClubModule.Statistics, ModuleGrantSource.Granted, DateOnly.FromDateTime(DateTime.UtcNow).AddDays(-2), null, null, null));
            await ctx.SaveChangesAsync();
        });

        (await SendAsync(new GetBooking(bookingId))).Players.Single().DisplayBadgeLevel.Should().Be(2);
    }
}

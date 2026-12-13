using Bookennis.Api.Business.Bookings;
using Bookennis.Api.Tests.TestUtils;
using Bookennis.Domain.Bookings;
using Bookennis.Global.Intervals;
using FluentAssertions;
using Xunit;

namespace Bookennis.Api.Tests.Business.Bookings;

public class GetBookingsTests(TestFixture fixture) : TestBase(fixture)
{
    [Fact]
    public async Task GetBookings_ReturnsBookingsInDateRange()
    {
        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        await QueryAsync(async ctx =>
        {
            var club = ctx.TestData().Club;
            var court = ctx.TestData().Court1;
            var member1 = ctx.TestData().Member1;
            var playMode = club.PlayModes[0];

            var fromToday = new DateTimeOffset(today.Year, today.Month, today.Day, 10, 0, 0, TimeSpan.Zero);
            ctx.Add(new Booking(club.Id, court.Id, playMode.Id, new DateTimeOffsetInterval(fromToday, fromToday.AddMinutes(90)), TimeZoneInfo.Local.Id, [member1.Id]));

            var fromYesterday = fromToday.AddDays(-1);
            ctx.Add(new Booking(club.Id, court.Id, playMode.Id, new DateTimeOffsetInterval(fromYesterday, fromYesterday.AddMinutes(90)), TimeZoneInfo.Local.Id, [member1.Id]));

            await ctx.SaveChangesAsync();
        });

        var result = await SendAsync(new GetBookings(today, today));

        result.Bookings.Should().HaveCount(1);
    }

    [Fact]
    public async Task GetBookings_NoBookingsInRange_ReturnsEmptyList()
    {
        var futureDate = DateOnly.FromDateTime(DateTime.UtcNow.AddYears(1));

        var result = await SendAsync(new GetBookings(futureDate, futureDate));

        result.Bookings.Should().BeEmpty();
    }
    [Fact]
    public async Task GetBookings_NewYorkClub_TheDaysAreLocalDaysOfTheClub()
    {
        var newYork = Domain.Clubs.ClubTimeZone.Get("America/New_York");
        var day = DateOnly.FromDateTime(DateTime.UtcNow).AddDays(5);
        var (eveningId, nextMorningId) = await QueryAsync(async ctx =>
        {
            var club = ctx.TestData().Club;
            club.SetRegion(Domain.User.Country.UnitedStates, "America/New_York", "usd");
            await ctx.SaveChangesAsync();

            // 20:00 in New York is 01:00 UTC of the next day; 08:00 of the next day is still the next day
            var evening = await MemberSeed.AddBooking(ctx, Domain.Clubs.ClubTimeZone.At(day, new TimeOnly(20, 0), newYork).ToUniversalTime(), TestDataSeed.Member1Id);
            var nextMorning = await MemberSeed.AddBooking(ctx, Domain.Clubs.ClubTimeZone.At(day.AddDays(1), new TimeOnly(8, 0), newYork).ToUniversalTime(), TestDataSeed.Member1Id);
            return (evening, nextMorning);
        });

        var result = await SendAsync(new GetBookings(day, day));

        result.Bookings.Select(b => b.BookingEntryId).Should().Equal(eveningId);
        (await SendAsync(new GetBookings(day.AddDays(1), day.AddDays(1)))).Bookings.Select(b => b.BookingEntryId).Should().Equal(nextMorningId);
    }
}

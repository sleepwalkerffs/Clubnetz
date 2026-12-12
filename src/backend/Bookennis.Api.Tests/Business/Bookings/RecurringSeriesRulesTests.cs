using System.Drawing;
using Bookennis.Api.Business.Bookings;
using Bookennis.Api.Business.CourtSales;
using Bookennis.Api.Tests.Business.CourtBlockings;
using Bookennis.Api.Tests.Business.CourtSales;
using Bookennis.Api.Tests.TestUtils;
using Bookennis.Domain.Bookings;
using Bookennis.Domain.Clubs;
using Bookennis.Domain.Exceptions;
using Bookennis.Domain.Members;
using Bookennis.Global.Intervals;
using Bookennis.Shared.Controller.Booking;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using NSubstitute.ClearExtensions;
using Xunit;

namespace Bookennis.Api.Tests.Business.Bookings;

/// <summary>
/// The rules of a series that hold for every way to reach it: the interval of a series edit, the season boundary,
/// the play mode's <c>AllowRecurring</c>, closed courts and bought slots (which only a treasurer cancels).
/// </summary>
public class RecurringSeriesRulesTests : TestBase
{
    private static readonly DateOnly Day = DateOnly.FromDateTime(DateTime.UtcNow).AddDays(3);

    public RecurringSeriesRulesTests(TestFixture fixture) : base(fixture)
    {
        // The domain service is a substitute: it accepts every edit
        GetInstance<IBookingDomainService>().ClearSubstitute();
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public async Task SeriesEdit_IntervalBelowOneWeek_IsRejectedAndKeepsTheSeries(int weeks)
    {
        var (first, later) = await SeedSeries();

        var act = () => SendAsync(SeriesEdit(first, CourtBlockingSeed.At(Day, 12, 13), recurrenceIntervalWeeks: weeks));

        (await act.Should().ThrowAsync<PreconditionException>()).Which.ErrorCode.Should().Be(nameof(BookRecurringCourt.ErrorCode.RecurrenceIntervalTooSmall));
        (await SeriesBookingIds(first)).Should().BeEquivalentTo(later.Select(b => b.Id).Append(first.Id));
    }

    [Fact]
    public async Task SeriesEdit_EndDateAfterTheSeason_CreatesNoOccurrenceAfterTheSeason()
    {
        var seasonEnd = Day.AddDays(8);
        await QueryAsync(async ctx =>
        {
            ctx.Add(new Season(TestDataSeed.ClubId, new DateOnlyInterval(Day.AddDays(-30), seasonEnd)));
            await ctx.SaveChangesAsync();
            return 0;
        });
        var (first, _) = await SeedSeries();

        await SendAsync(SeriesEdit(first, CourtBlockingSeed.At(Day, 12, 13), endDate: Day.AddDays(60)));

        var intervals = await QueryAsync(ctx => ctx.Bookings.AsNoTracking().Where(b => b.RecurringBookingSeriesId == first.RecurringBookingSeriesId).OrderBy(b => b.Interval.From).Select(b => b.Interval).ToListAsync());
        // The first is the edited occurrence (the domain service is a substitute and leaves it as it is)
        intervals.Skip(1).Should().Equal(CourtBlockingSeed.At(Day.AddDays(7), 12, 13));
    }

    [Fact]
    public async Task SeriesEdit_ToAPlayModeWithoutRecurring_IsRejected()
    {
        var (first, later) = await SeedSeries();
        var otherPlayModeId = await QueryAsync(async ctx =>
        {
            var playMode = ctx.TestData().Club.AddPlayMode(new Club.PlayModeDto([MemberRole.User], Color.Red, null, false, "No series", null, false, false));
            await ctx.SaveChangesAsync();
            return playMode.Id;
        });

        var act = () => SendAsync(SeriesEdit(first, CourtBlockingSeed.At(Day, 12, 13), playModeId: otherPlayModeId));

        (await act.Should().ThrowAsync<PreconditionException>()).Which.ErrorCode.Should().Be(nameof(BookRecurringCourt.ErrorCode.PlayModeDoesNotAllowRecurring));
        (await SeriesBookingIds(first)).Should().BeEquivalentTo(later.Select(b => b.Id).Append(first.Id));
    }

    [Fact]
    public async Task SeriesEdit_LaterOccurrenceOnAClosedCourt_IsSkipped()
    {
        var (first, _) = await SeedSeries();
        await QueryAsync(async ctx =>
        {
            var closed = CourtBlockingSeed.AllDay(Day.AddDays(7));
            ctx.TestData().Court1.SetInactive(closed);
            await ctx.SaveChangesAsync();
            return 0;
        });

        await SendAsync(SeriesEdit(first, CourtBlockingSeed.At(Day, 12, 13)));

        var intervals = await QueryAsync(ctx => ctx.Bookings.AsNoTracking().Where(b => b.RecurringBookingSeriesId == first.RecurringBookingSeriesId).OrderBy(b => b.Interval.From).Select(b => b.Interval).ToListAsync());
        // The first is the edited occurrence (the domain service is a substitute and leaves it as it is)
        intervals.Skip(1).Should().Equal(CourtBlockingSeed.At(Day.AddDays(14), 12, 13));
    }

    [Fact]
    public async Task EditThroughTheSeriesEndpoint_BoughtBooking_IsRejected()
    {
        var (buyerUserId, bookingId) = await SeedBoughtBooking();
        var playModeId = await QueryAsync(ctx => ctx.PlayModes.Select(p => p.Id).FirstAsync());

        var act = () => SendAsync(new EditRecurringBooking(bookingId, TestDataSeed.Court1Id, CourtSaleSeed.Tomorrow(localHour: 12), null,
            playModeId, [], RecurringEditScope.Single, null, null, null, buyerUserId));

        (await act.Should().ThrowAsync<PreconditionException>()).Which.ErrorCode.Should().Be(nameof(CourtPurchaseErrorCode.BookingIsBought));
    }

    [Theory]
    [InlineData(RecurringDeleteScope.Single)]
    [InlineData(RecurringDeleteScope.ThisAndFollowing)]
    public async Task DeleteThroughTheSeriesEndpoint_BoughtBooking_IsRejected(RecurringDeleteScope scope)
    {
        var (_, bookingId) = await SeedBoughtBooking();

        var act = () => SendAsync(new DeleteRecurringBooking(bookingId, scope));

        (await act.Should().ThrowAsync<PreconditionException>()).Which.ErrorCode.Should().Be(nameof(CourtPurchaseErrorCode.BookingIsBought));
        (await QueryAsync(ctx => ctx.Bookings.AnyAsync(b => b.Id == bookingId))).Should().BeTrue();
    }

    [Fact]
    public async Task EditThroughTheSeriesEndpoint_BookingOfAnotherClub_IsNotFound()
    {
        var act = () => SendAsync(new EditRecurringBooking(987_654_321, TestDataSeed.Court1Id, CourtBlockingSeed.At(Day, 12, 13), null, 1, [TestDataSeed.Member1Id],
            RecurringEditScope.Single, null, null, null, TestDataSeed.UserId));

        await act.Should().ThrowAsync<Fusonic.Extensions.Common.Entities.EntityNotFoundException>();
    }

    [Fact]
    public async Task PlainEdit_OfAnOccurrence_ExcludesItFromLaterSeriesEdits()
    {
        var (_, later) = await SeedSeries();
        var occurrence = later[0];

        await SendAsync(new EditBooking(occurrence.Id, TestDataSeed.Court1Id, CourtBlockingSeed.At(Day.AddDays(7), 15, 16), null, occurrence.PlayModeId,
            [TestDataSeed.Member1Id], null, TestDataSeed.UserId));

        (await QueryAsync(ctx => ctx.Bookings.SingleAsync(b => b.Id == occurrence.Id))).IsExcludedFromSeries.Should().BeTrue();
    }

    [Fact]
    public async Task NewSeries_OverADaylightSavingChange_KeepsTheLocalTimeOfTheClub()
    {
        // The next change of the clocks in Vienna; the series starts the week before and ends the week after
        var change = DateOnly.FromDateTime(DateTime.UtcNow).AddDays(7);
        while (ClubTimeZone.Default.GetUtcOffset(change.ToDateTime(new TimeOnly(12, 0))) == ClubTimeZone.Default.GetUtcOffset(change.AddDays(-1).ToDateTime(new TimeOnly(12, 0))))
            change = change.AddDays(1);
        var first = change.AddDays(-3);

        var playModeId = await QueryAsync(async ctx =>
        {
            var today = DateOnly.FromDateTime(DateTime.UtcNow);
            ctx.Add(new Season(TestDataSeed.ClubId, new DateOnlyInterval(today.AddDays(-30), change.AddDays(60))));
            var playMode = ctx.TestData().Club.PlayModes[0];
            playMode.Update(playMode.AllowedRoles, playMode.Color, playMode.FixedPlayerCount, playMode.IsChargingBookingSubscription, playMode.Name,
                playMode.FixedDuration, playMode.CanOverbook, playMode.CommentAllowed, playMode.MaxBookingsPerSeason, allowRecurring: true);
            await ctx.SaveChangesAsync();
            return playMode.Id;
        });

        await SendAsync(new BookRecurringCourt(TestDataSeed.Court1Id, CourtBlockingSeed.At(first, 10, 11), null, playModeId, [TestDataSeed.Member1Id], 1,
            first.AddDays(14), null, TestDataSeed.UserId));

        var intervals = await QueryAsync(ctx => ctx.Bookings.AsNoTracking().Where(b => b.RecurringBookingSeriesId != null).OrderBy(b => b.Interval.From).Select(b => b.Interval).ToListAsync());
        intervals.Should().Equal(CourtBlockingSeed.At(first, 10, 11), CourtBlockingSeed.At(first.AddDays(7), 10, 11), CourtBlockingSeed.At(first.AddDays(14), 10, 11));
        intervals[0].From.UtcDateTime.TimeOfDay.Should().NotBe(intervals[1].From.UtcDateTime.TimeOfDay, "the clocks changed in between");
    }

    [Fact]
    public async Task NewSeries_EndDateAfterTheSeason_IsStoredAsTheSeasonEnd()
    {
        var seasonEnd = Day.AddDays(10);
        var playModeId = await QueryAsync(async ctx =>
        {
            ctx.Add(new Season(TestDataSeed.ClubId, new DateOnlyInterval(Day.AddDays(-30), seasonEnd)));
            var playMode = ctx.TestData().Club.PlayModes[0];
            playMode.Update(playMode.AllowedRoles, playMode.Color, playMode.FixedPlayerCount, playMode.IsChargingBookingSubscription, playMode.Name,
                playMode.FixedDuration, playMode.CanOverbook, playMode.CommentAllowed, playMode.MaxBookingsPerSeason, allowRecurring: true);
            await ctx.SaveChangesAsync();
            return playMode.Id;
        });

        await SendAsync(new BookRecurringCourt(TestDataSeed.Court1Id, CourtBlockingSeed.At(Day, 10, 11), null, playModeId, [TestDataSeed.Member1Id], 1,
            Day.AddDays(100), null, TestDataSeed.UserId));

        (await QueryAsync(ctx => ctx.RecurringBookingSeries.SingleAsync())).EndDate.Should().Be(seasonEnd);
        (await QueryAsync(ctx => ctx.Bookings.CountAsync(b => b.RecurringBookingSeriesId != null))).Should().Be(2);
    }

    private Task<(int BuyerUserId, int BookingId)> SeedBoughtBooking()
        => QueryAsync(async ctx =>
        {
            await CourtSaleSeed.EnableSales(ctx);
            var (userId, buyer) = await CourtSaleSeed.AddBuyer(ctx);
            var purchase = await CourtSaleSeed.AddPurchase(ctx, buyer, CourtSaleSeed.Tomorrow());
            return (userId, purchase.BookingId!.Value);
        });

    private Task<List<int>> SeriesBookingIds(Booking first)
        => QueryAsync(ctx => ctx.Bookings.Where(b => b.RecurringBookingSeriesId == first.RecurringBookingSeriesId).Select(b => b.Id).ToListAsync());

    private EditRecurringBooking SeriesEdit(Booking first, DateTimeOffsetInterval interval, int? recurrenceIntervalWeeks = null, DateOnly? endDate = null, int? playModeId = null)
        => new(first.Id, TestDataSeed.Court1Id, interval, null, playModeId ?? first.PlayModeId, [TestDataSeed.Member1Id], RecurringEditScope.ThisAndFollowing,
            recurrenceIntervalWeeks, endDate, null, TestDataSeed.UserId);

    /// <summary>A weekly series from <see cref="Day"/> 10-11 (Vienna) with three occurrences, the last on <see cref="Day"/> + 14.</summary>
    private Task<(Booking First, List<Booking> Later)> SeedSeries()
        => QueryAsync(async ctx =>
        {
            var playModeId = ctx.TestData().Club.PlayModes[0].Id;
            var series = new RecurringBookingSeries(TestDataSeed.ClubId, TestDataSeed.Court1Id, playModeId, Day.DayOfWeek, new TimeOnly(10, 0), new TimeOnly(11, 0),
                ClubTimeZone.DefaultId, 1, Day, Day.AddDays(14), null, [TestDataSeed.Member1Id]);
            ctx.Add(series);
            await ctx.SaveChangesAsync();

            var bookings = Enumerable.Range(0, 3)
                .Select(week => new Booking(TestDataSeed.ClubId, TestDataSeed.Court1Id, playModeId, CourtBlockingSeed.At(Day.AddDays(7 * week), 10, 11), ClubTimeZone.DefaultId, [TestDataSeed.Member1Id], null, series.Id))
                .ToList();
            ctx.AddRange(bookings);
            await ctx.SaveChangesAsync();
            return (bookings[0], bookings.Skip(1).ToList());
        });
}

using System.ComponentModel.DataAnnotations;
using Bookennis.Api.Business.CourtBlockings;
using Bookennis.Api.Business.CourtSales;
using Bookennis.Api.Business.Clubs;
using Bookennis.Api.Data;
using Bookennis.Domain.Bookings;
using Bookennis.Domain.Clubs;
using Bookennis.Domain.Exceptions;
using Bookennis.Domain.Members;
using Bookennis.Global.Intervals;
using Bookennis.Shared.Controller.Booking;
using EntityFrameworkCore.Projectables.Extensions;
using Fusonic.Extensions.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;

namespace Bookennis.Api.Business.Bookings;

/// <remarks><c>TimeZoneInfoId</c>: Ignored: the series is planned in the club's time zone (<c>Club.TimeZoneId</c>).</remarks>
public record EditRecurringBooking(
    [Required] int BookingEntryId,
    [Required] int CourtId,
    [Required] DateTimeOffsetInterval Interval,
    string? TimeZoneInfoId,
    [Required] int PlayModeId,
    [Required] List<int> Players,
    [Required] RecurringEditScope Scope,
    int? RecurrenceIntervalWeeks,
    DateOnly? EndDate,
    string? Comment,
    int UserId
) : ICommand
{
    public enum ErrorCode
    {
        BookingNotPartOfSeries = 0
    }

    public class Handler(AppDbContext context, IBookingDomainService bookingService) : AsyncRequestHandler<EditRecurringBooking>
    {
        protected override async Task Handle(EditRecurringBooking request, CancellationToken cancellationToken)
        {
            var booking = await context.Bookings
                .Include(b => b.Players)
                .SingleRequiredAsync(b => b.Id == request.BookingEntryId, cancellationToken);

            // A bought slot is cancelled by a treasurer, also when it is reached through the series endpoints
            await context.EnsureNotBought(booking.Id, cancellationToken);

            if (request.Scope == RecurringEditScope.Single)
            {
                await HandleSingleEdit(request, booking, cancellationToken);
            }
            else
            {
                await HandleSeriesEdit(request, booking, cancellationToken);
            }
        }

        /// <summary>
        /// Moves or changes one occurrence: exactly the rules of <see cref="EditBooking"/> (shared <see cref="BookingEditRules"/> and
        /// <see cref="BookingContextBuilder"/>), then the occurrence is excluded from later series edits.
        /// </summary>
        private async Task HandleSingleEdit(EditRecurringBooking request, Booking booking, CancellationToken cancellationToken)
        {
            var hasElevatedRole = await BookingEditRules.EnsureMayEdit(context, booking, request.UserId, cancellationToken);

            var builder = await BookingContextBuilder.Load(
                context,
                request.PlayModeId,
                [request.CourtId],
                request.Players,
                request.UserId,
                [request.Interval],
                cancellationToken,
                editedBookingId: booking.Id);

            var bookingContext = await builder.BuildContext(request.CourtId, request.Interval, [], cancellationToken)
                with { SkipPastBookingValidation = hasElevatedRole };

            bookingService.EditBooking(bookingContext, booking, request.Interval, builder.Region.TimeZoneId, request.Comment);
            booking.ExcludeFromSeries();

            await context.SaveChangesAsync(cancellationToken);
        }

        private async Task HandleSeriesEdit(EditRecurringBooking request, Booking booking, CancellationToken cancellationToken)
        {
            if (booking.RecurringBookingSeriesId is null)
                throw new PreconditionException(ErrorCode.BookingNotPartOfSeries, "Booking is not part of a recurring series");

            // An interval below one week would never move on to the next occurrence
            if (request.RecurrenceIntervalWeeks is < 1)
                throw new PreconditionException(BookRecurringCourt.ErrorCode.RecurrenceIntervalTooSmall, "RecurrenceIntervalWeeks must be at least 1");

            var hasElevatedRole = await BookingEditRules.EnsureMayEdit(context, booking, request.UserId, cancellationToken);

            var series = await context.RecurringBookingSeries
                .Include(s => s.SeriesPlayers)
                .SingleRequiredAsync(s => s.Id == booking.RecurringBookingSeriesId, cancellationToken);

            // The series moves to another play mode: like a new series, that play mode must allow recurring bookings
            var playMode = await context.PlayModes.FindRequiredAsync(request.PlayModeId, cancellationToken);
            if (playMode.Id != series.PlayModeId && !playMode.AllowRecurring)
                throw new PreconditionException(BookRecurringCourt.ErrorCode.PlayModeDoesNotAllowRecurring, "Play mode does not allow recurring bookings");

            // The series is planned in the club's time zone, never the browser's
            var region = await context.GetClubRegion(series.ClubId, cancellationToken);
            var tz = region.TimeZone;
            // The date the member picked: moving the occurrence to another day moves the series to that weekday
            var editFromDate = DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeFromUtc(request.Interval.From.UtcDateTime, tz));

            await context.LockCourts(series.ClubId, cancellationToken);

            // The later occurrences go (individually edited ones stay) and are created again below. They are removed before the
            // edited occurrence is checked, so moving it onto the slot of a later occurrence is not a conflict with the own series.
            // A failed check rolls this back with the transaction of the command.
            var laterBookings = await context.Bookings
                .Where(b => b.RecurringBookingSeriesId == series.Id
                    && b.Id != booking.Id
                    && b.Interval.From >= booking.Interval.From
                    && !b.IsExcludedFromSeries)
                .ToListAsync(cancellationToken);

            context.Bookings.RemoveRange(laterBookings);
            await context.SaveChangesAsync(cancellationToken);

            // The edited occurrence keeps its id (the detail page stays on it) and goes through exactly the rules of a single edit:
            // who may book for the players, opening hours, inactive or blocked courts, conflicts, enrollment
            var builder = await BookingContextBuilder.Load(
                context,
                request.PlayModeId,
                [request.CourtId],
                request.Players,
                request.UserId,
                [request.Interval],
                cancellationToken,
                editedBookingId: booking.Id);

            var bookingContext = await builder.BuildContext(request.CourtId, request.Interval, [], cancellationToken)
                with { SkipPastBookingValidation = hasElevatedRole };

            bookingService.EditBooking(bookingContext, booking, request.Interval, builder.Region.TimeZoneId, request.Comment);

            // Update series template
            var newStartTime = TimeOnly.FromDateTime(TimeZoneInfo.ConvertTimeFromUtc(request.Interval.From.UtcDateTime, tz));
            var newEndTime = TimeOnly.FromDateTime(TimeZoneInfo.ConvertTimeFromUtc(request.Interval.To.UtcDateTime, tz));
            var newIntervalWeeks = request.RecurrenceIntervalWeeks ?? series.RecurrenceIntervalWeeks;

            series.Update(
                request.CourtId,
                request.PlayModeId,
                editFromDate.DayOfWeek,
                newStartTime,
                newEndTime,
                region.TimeZoneId,
                newIntervalWeeks,
                editFromDate,
                request.EndDate ?? series.EndDate,
                request.Comment,
                request.Players);

            await context.SaveChangesAsync(cancellationToken);

            // Determine end date for regeneration
            var today = region.Today();
            var activeSeason = await context.Seasons
                .Where(s => s.ClubId == series.ClubId && s.Period.From <= today && today <= s.Period.To)
                .AsNoTracking()
                .FirstOrDefaultAsync(cancellationToken);

            // Never beyond the active season, also when the series or the request names a later end date
            var seriesEndDate = series.EndDate ?? activeSeason?.Period.To ?? editFromDate.AddMonths(6);
            if (activeSeason is not null && seriesEndDate > activeSeason.Period.To)
                seriesEndDate = activeSeason.Period.To;
            var duration = request.Interval.To - request.Interval.From;

            // Regenerate the later occurrences, the edited one is the first
            var current = editFromDate.AddDays(7 * newIntervalWeeks);
            var court = await context.Courts.FindRequiredAsync(request.CourtId, cancellationToken);

            while (current <= seriesEndDate)
            {
                var occurrenceStart = ClubTimeZone.At(current, newStartTime, tz);
                var occurrenceEnd = occurrenceStart.Add(duration);
                var occurrenceInterval = new DateTimeOffsetInterval(occurrenceStart.ToUniversalTime(), occurrenceEnd.ToUniversalTime());

                // Skip dates where an individually edited (excluded) booking from this series exists
                var dayStart = region.StartOfDay(current).ToUniversalTime();
                var dayEnd = region.StartOfDay(current.AddDays(1)).ToUniversalTime();
                var hasExcludedBooking = await context.Bookings
                    .AnyAsync(b => b.IsExcludedFromSeries
                        && b.RecurringBookingSeriesId == series.Id
                        && b.Interval.From >= dayStart
                        && b.Interval.From < dayEnd, cancellationToken);

                if (hasExcludedBooking)
                {
                    current = current.AddDays(7 * newIntervalWeeks);
                    continue;
                }

                if (!playMode.CanOverbook)
                {
                    var hasConflict = await context.Bookings
                        .AnyAsync(b => b.CourtId == request.CourtId && b.Interval.Intersects(occurrenceInterval), cancellationToken);
                    if (hasConflict)
                    {
                        current = current.AddDays(7 * newIntervalWeeks);
                        continue;
                    }
                }

                // Closed or blocked courts can't be booked, not even with an overbooking play mode
                if (court.IsInactive(occurrenceInterval) || await context.IsCourtBlocked(request.CourtId, occurrenceInterval, cancellationToken))
                {
                    current = current.AddDays(7 * newIntervalWeeks);
                    continue;
                }

                var newBooking = new Booking(
                    series.ClubId,
                    request.CourtId,
                    request.PlayModeId,
                    occurrenceInterval,
                    region.TimeZoneId,
                    request.Players,
                    request.Comment,
                    series.Id);

                context.Bookings.Add(newBooking);
                current = current.AddDays(7 * newIntervalWeeks);
            }

            await context.SaveChangesAsync(cancellationToken);
        }
    }
}

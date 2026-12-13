using System.ComponentModel.DataAnnotations;
using Bookennis.Api.Business.CourtSales;
using Bookennis.Api.Data;
using Bookennis.Domain.Bookings;
using Bookennis.Global.Intervals;
using Fusonic.Extensions.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;

namespace Bookennis.Api.Business.Bookings;

/// <remarks><c>TimeZoneInfoId</c>: Ignored: bookings are stored with the club's time zone (<c>Club.TimeZoneId</c>).</remarks>
public record EditBooking(
    [Required] int BookingEntryId,
    [Required] int CourtId,
    [Required] DateTimeOffsetInterval Interval,
    string? TimeZoneInfoId,
    [Required] int PlayModeId,
    [Required] List<int> Players,
    string? Comment,
    int UserId
) : ICommand
{
    public enum ErrorCode
    {
        CannotEditBookingFromThePast = 0,

        /// <summary>Kept for the numbering; the check is in <see cref="BookingContextBuilder"/> and reports <see cref="BookCourt.ErrorCode.UserNotAllowedToBook"/> (same name).</summary>
        UserNotAllowedToBook = 1,

        /// <summary>A team practice is cancelled and booked again on My teams, so the practice time of the team is checked.</summary>
        TeamPracticeCannotBeEdited = 2,
    }

    public class Handler(AppDbContext context, IBookingDomainService bookingService) : AsyncRequestHandler<EditBooking>
    {
        protected override async Task Handle(EditBooking request, CancellationToken cancellationToken)
        {
            var existingBooking = await context.Bookings
                .Include(b => b.Players)
                .SingleRequiredAsync(b => b.Id == request.BookingEntryId, cancellationToken);

            var hasElevatedRole = await BookingEditRules.EnsureMayEdit(context, existingBooking, request.UserId, cancellationToken);
            await context.EnsureNotBought(existingBooking.Id, cancellationToken);

            var builder = await BookingContextBuilder.Load(
                context,
                request.PlayModeId,
                [request.CourtId],
                request.Players,
                request.UserId,
                [request.Interval],
                cancellationToken,
                editedBookingId: existingBooking.Id);

            var bookingContext = await builder.BuildContext(request.CourtId, request.Interval, [], cancellationToken)
                with { SkipPastBookingValidation = hasElevatedRole };

            bookingService.EditBooking(bookingContext, existingBooking, request.Interval, builder.Region.TimeZoneId, request.Comment);

            // An occurrence of a series changed on its own: like a single edit of the series, later series edits leave it alone
            if (existingBooking.RecurringBookingSeriesId is not null)
                existingBooking.ExcludeFromSeries();

            await context.SaveChangesAsync(cancellationToken);
        }
    }
}

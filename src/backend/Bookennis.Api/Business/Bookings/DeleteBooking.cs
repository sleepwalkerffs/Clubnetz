using Bookennis.Api.Business.Notifications;
using Bookennis.Api.Business.Push;
using Bookennis.Api.Business.CourtSales;
using Bookennis.Api.Business.Teams;
using Bookennis.Api.Data;
using Bookennis.Api.Infrastructure.User;
using Bookennis.Domain.Exceptions;
using Fusonic.Extensions.Common.Security;
using Fusonic.Extensions.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;

namespace Bookennis.Api.Business.Bookings;

public record DeleteBooking(int BookingEntryId) : ICommand
{
    public enum ErrorCode
    {
        CannotDeleteBookingFromThePast = 0
    }

    public class Handler(AppDbContext context, IBookingPushNotifier pushNotifier, IBookingEmailNotifier emailNotifier, ITeamMatchPushNotifier matchNotifier, IUserAccessor userAccessor)
        : AsyncRequestHandler<DeleteBooking>
    {
        protected override async Task Handle(DeleteBooking request, CancellationToken cancellationToken)
        {
            var gracePeriod = await context.Clubs.Select(x => x.BookingGracePeriodInMinutes).SingleRequiredAsync(cancellationToken);

            var booking = await context.Bookings.FindRequiredAsync(request.BookingEntryId, cancellationToken);
            if (booking.Interval.From < DateTimeOffset.UtcNow.AddMinutes((-gracePeriod) ?? 0))
                throw new PreconditionException(ErrorCode.CannotDeleteBookingFromThePast, "Cannot delete booking in the past");

            await context.EnsureNotBought(booking.Id, cancellationToken);

            // A court of a team match: the match goes on without it (the last court can't go, the match is cancelled on the Teams page)
            var match = booking.TeamMatchId is { } matchId
                ? await context.TeamMatches.FirstOrDefaultAsync(m => m.Id == matchId, cancellationToken)
                : null;
            match?.RemoveCourt(booking.CourtId);

            await pushNotifier.BookingDeleted(booking.Id, cancellationToken);
            await emailNotifier.BookingDeleted(booking.Id, cancellationToken);

            context.Bookings.Remove(booking);
            await context.SaveChangesAsync(cancellationToken);

            if (match is not null)
                // Who deleted it doesn't get the push (a job without a user: everybody does)
                await matchNotifier.MatchChanged(match.Id, userAccessor.TryGetUserId(out var userId) ? userId : 0, cancellationToken);
        }
    }
}

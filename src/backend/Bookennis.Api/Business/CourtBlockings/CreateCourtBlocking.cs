using Bookennis.Api.Business.CourtSales;
using Bookennis.Api.Data;
using Bookennis.Domain.Courts;

namespace Bookennis.Api.Business.CourtBlockings;

/// <summary>
/// Blocks courts for a time window. Upcoming bookings in the blocked time are deleted and their players are notified
/// (see <see cref="DomainEventHandlers.DeleteBookingsOnCourtBlocking"/>), which has to be confirmed with <c>DeleteConflictingBookings</c>.
/// </summary>
public record CreateCourtBlocking(int ClubId, CourtBlocking.BlockingData Data, bool DeleteConflictingBookings) : ICommand<int>
{
    public class Handler(AppDbContext context) : IRequestHandler<CreateCourtBlocking, int>
    {
        public async Task<int> Handle(CreateCourtBlocking request, CancellationToken cancellationToken)
        {
            // One after the other with the bookings of the club: a booking saved at the same time can't slip past the deletion of the conflicts
            await context.LockCourts(request.ClubId, cancellationToken);

            var blocking = new CourtBlocking(request.ClubId, await request.Data.InClubTimeZone(context, request.ClubId, cancellationToken));

            await context.EnsureCourtsBelongToClub(request.ClubId, request.Data.CourtIds, cancellationToken);
            await context.EnsureConflictsAreConfirmed(blocking, request.DeleteConflictingBookings, cancellationToken);

            context.CourtBlockings.Add(blocking);
            await context.SaveChangesAsync(cancellationToken);

            return blocking.Id;
        }
    }
}

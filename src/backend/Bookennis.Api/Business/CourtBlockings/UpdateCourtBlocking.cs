using Bookennis.Api.Business.CourtSales;
using Bookennis.Api.Data;
using Bookennis.Domain.Courts;
using Bookennis.Domain.Courts.Events;

namespace Bookennis.Api.Business.CourtBlockings;

/// <summary>Replaces all data of a court blocking. Like creating one, added courts or times delete the upcoming bookings in the blocked time.</summary>
public record UpdateCourtBlocking(int ClubId, int CourtBlockingId, CourtBlocking.BlockingData Data, bool DeleteConflictingBookings) : ICommand
{
    public class Handler(AppDbContext context) : IRequestHandler<UpdateCourtBlocking>
    {
        public async Task<Unit> Handle(UpdateCourtBlocking request, CancellationToken cancellationToken)
        {
            // One after the other with the bookings of the club: a booking saved at the same time can't slip past the deletion of the conflicts
            await context.LockCourts(request.ClubId, cancellationToken);

            var blocking = await context.CourtBlockings.GetBlockingWithDetails(request.ClubId, request.CourtBlockingId, cancellationToken);

            blocking.Update(await request.Data.InClubTimeZone(context, request.ClubId, cancellationToken));

            await context.EnsureCourtsBelongToClub(request.ClubId, request.Data.CourtIds, cancellationToken);

            // Renaming a blocking or removing a court does not touch any bookings
            if (blocking.Events.OfType<CourtBlockedDomainEvent>().Any())
                await context.EnsureConflictsAreConfirmed(blocking, request.DeleteConflictingBookings, cancellationToken);

            await context.SaveChangesAsync(cancellationToken);

            return default;
        }
    }
}

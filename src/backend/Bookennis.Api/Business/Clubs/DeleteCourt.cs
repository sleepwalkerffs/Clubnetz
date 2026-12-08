using Bookennis.Api.Business.Permissions;
using Bookennis.Api.Data;
using Bookennis.Domain.Courts;
using Bookennis.Domain.Exceptions;
using Bookennis.Domain.Permissions;
using Fusonic.Extensions.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;

namespace Bookennis.Api.Business.Clubs;

/// <summary>
/// Deletes a court of the current club that was never used: no booking (also none in the past), no recurring series, no court purchase
/// and no play request names it (<see cref="Court.ErrorCode.CourtHasBookings"/>; such a court is closed instead, so the history stays).
/// Play modes, price rules and blockings for some courts no longer list it; a price rule or blocking that only had this court is deleted
/// (a price rule without courts would be for every court). Grants for the court go too. Removed courts are never credited by billing.
/// </summary>
public record DeleteCourt(int CourtId) : ICommand
{
    public class Handler(AppDbContext context) : IRequestHandler<DeleteCourt>
    {
        public async Task<Unit> Handle(DeleteCourt request, CancellationToken cancellationToken)
        {
            var court = await context.Courts.SingleRequiredAsync(x => x.Id == request.CourtId, cancellationToken);
            var clubId = court.ClubId;
            var courtId = court.Id;

            // Every filter ignored: the foreign keys would delete these rows with the court
            var isUsed = await context.Bookings.IgnoreQueryFilters().AnyAsync(b => b.ClubId == clubId && b.CourtId == courtId, cancellationToken)
                         || await context.RecurringBookingSeries.IgnoreQueryFilters().AnyAsync(s => s.ClubId == clubId && s.CourtId == courtId, cancellationToken)
                         || await context.CourtPurchases.IgnoreQueryFilters().AnyAsync(p => p.ClubId == clubId && p.CourtId == courtId, cancellationToken)
                         || await context.PlayRequests.IgnoreQueryFilters().AnyAsync(r => r.ClubId == clubId && r.CourtIds.Contains(courtId), cancellationToken);
            if (isUsed)
                throw new PreconditionException(Court.ErrorCode.CourtHasBookings, $"Court {courtId} has bookings.");

            var playModes = await context.PlayModes.IgnoreQueryFilters()
                .Where(p => p.ClubId == clubId && p.CourtIds.Contains(courtId))
                .ToListAsync(cancellationToken);
            foreach (var playMode in playModes)
                playMode.RestrictToCourts(playMode.CourtIds.Where(id => id != courtId));

            var priceRules = await context.CourtPriceRules
                .Where(r => r.ClubId == clubId && r.CourtIds.Contains(courtId))
                .ToListAsync(cancellationToken);
            foreach (var rule in priceRules.Where(rule => !rule.RemoveCourt(courtId)))
                context.CourtPriceRules.Remove(rule);

            var blockings = await context.CourtBlockings
                .Include(b => b.Courts)
                .Include(b => b.Occurrences)
                .Where(b => b.ClubId == clubId && b.Courts.Any(c => c.CourtId == courtId))
                .ToListAsync(cancellationToken);
            foreach (var blocking in blockings.Where(blocking => !blocking.RemoveCourt(courtId)))
                context.CourtBlockings.Remove(blocking);

            await PermissionGrantCleanup.RemoveForResource(context, clubId, PermissionResourceType.Court, courtId, cancellationToken);
            context.Courts.Remove(court);
            await context.SaveChangesAsync(cancellationToken);
            return default;
        }
    }
}

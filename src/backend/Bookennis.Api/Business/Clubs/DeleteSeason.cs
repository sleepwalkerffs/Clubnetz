using Bookennis.Api.Data;
using Bookennis.Domain.Exceptions;
using Bookennis.Domain.Memberships;
using Fusonic.Extensions.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;

namespace Bookennis.Api.Business.Clubs;

public record DeleteSeason(int SeasonId) : ICommand
{
    public enum ErrorCode
    {
        /// <summary>Membership fees were paid for the season. Its orders are the record of these payments.</summary>
        SeasonHasPayments = 0,

        /// <summary>Teams of the season have upcoming practices: they are cancelled on the teams page (deleting the team) first.</summary>
        SeasonHasTeamPractices = 1,
    }

    public class Handler(AppDbContext context) : IRequestHandler<DeleteSeason>
    {
        public async Task<Unit> Handle(DeleteSeason request, CancellationToken cancellationToken)
        {
            var club = await context.Clubs
                .Include(c => c.Seasons)
                .SingleRequiredAsync(cancellationToken);

            var hasPayments = await context.MembershipOrders.AnyAsync(
                o => o.SeasonId == request.SeasonId && (o.Status == MembershipOrderStatus.Paid || o.Status == MembershipOrderStatus.Processing),
                cancellationToken);

            if (hasPayments)
                throw new PreconditionException(ErrorCode.SeasonHasPayments, "A season with paid membership fees can't be deleted.");

            var now = DateTimeOffset.UtcNow;
            // Practices and matches (away matches have no bookings)
            var hasPractices = await context.Bookings.AnyAsync(
                    b => b.TeamId != null && b.Interval.To > now && context.Teams.Any(t => t.Id == b.TeamId && t.SeasonId == request.SeasonId),
                    cancellationToken)
                || await context.TeamMatches.AnyAsync(
                    m => m.StartsAt > now && context.Teams.Any(t => t.Id == m.TeamId && t.SeasonId == request.SeasonId),
                    cancellationToken);

            if (hasPractices)
                throw new PreconditionException(ErrorCode.SeasonHasTeamPractices, "A season whose teams have upcoming practices can't be deleted.");

            // Orders nobody paid go with the season. They are removed first because they point to the plans of the season.
            var orders = await context.MembershipOrders.Where(o => o.SeasonId == request.SeasonId).ToListAsync(cancellationToken);
            context.MembershipOrders.RemoveRange(orders);

            club.RemoveSeason(request.SeasonId);

            await context.SaveChangesAsync(cancellationToken);
            return default;
        }
    }
}

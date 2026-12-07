using Bookennis.Api.Business.Billing;
using Bookennis.Api.Data;
using Bookennis.Domain.Billing;
using Bookennis.Domain.Courts;
using Bookennis.Domain.Exceptions;
using Fusonic.Extensions.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;

namespace Bookennis.Api.Business.Clubs;

/// <summary>
/// Adds a court to the current club. It is placed after the existing courts. Without a sport it is for the club's main sport, and without
/// <paramref name="IsIndoor"/> it is indoors when its sport is played indoors (squash, badminton, table tennis, billiards).
/// A club with a subscription for this year can't have more courts than it paid for: it books more courts first
/// (<see cref="AddClubCourts"/>). The platform admin adds courts without that limit.
/// </summary>
public record AddCourt(string Name, string Alias, bool? IsIndoor = null, Sport? Sport = null) : ICommand<int>
{
    public class Handler(AppDbContext context) : IRequestHandler<AddCourt, int>
    {
        public async Task<int> Handle(AddCourt request, CancellationToken cancellationToken)
        {
            var club = await context.Clubs.SingleRequiredAsync(cancellationToken);
            await EnsurePaidCourtLeft(club.Id, cancellationToken);
            var sortOrder = (await context.Courts.MaxAsync(c => (int?)c.SortOrder, cancellationToken) ?? 0) + 1;

            var court = new Court(club.Id, request.Name.Trim(), request.Alias.Trim(), sortOrder);

            court.SetSport(request.Sport ?? club.MainSport);
            court.SetIndoor(request.IsIndoor ?? court.Sport.IsIndoorSport());
            context.Courts.Add(court);

            await context.SaveChangesAsync(cancellationToken);
            return court.Id;
        }

        private async Task EnsurePaidCourtLeft(int clubId, CancellationToken cancellationToken)
        {
            var subscription = await context.GetSubscription(clubId, cancellationToken);
            if (subscription is null)
                return;

            var today = (await context.GetClubRegion(clubId, cancellationToken)).Today();
            if (!subscription.CoversYear(today.Year))
                return;

            if (await context.CountCourts(clubId, cancellationToken) >= subscription.PaidCourts)
                throw new PreconditionException(BillingErrorCode.BillingCourtLimitReached, [subscription.PaidCourts.ToString()], $"The club paid for {subscription.PaidCourts} courts.");
        }
    }
}

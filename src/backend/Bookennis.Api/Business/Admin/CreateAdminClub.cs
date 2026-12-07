using Bookennis.Api.Business.Clubs;
using Bookennis.Api.Data;
using Bookennis.Domain.Billing;
using Bookennis.Domain.Clubs;
using Bookennis.Domain.Courts;
using Bookennis.Global.Intervals;

namespace Bookennis.Api.Business.Admin;

/// <summary>The platform administrator creates a club; it gets a trial of the basis for <see cref="TrialDays"/> days.</summary>
public record CreateAdminClub(string Name, TimeOnlyInterval OpeningHours, TimeOnlyInterval PrimeTimeHours, int? BookingGracePeriodInMinutes, Domain.User.Country Country = Domain.User.Country.Austria, string TimeZoneId = ClubTimeZone.DefaultId, string Currency = Club.DefaultCurrency, Sport MainSport = Sport.Tennis) : ICommand<int>
{
    public const int TrialDays = 30;

    public class Handler(AppDbContext context) : IRequestHandler<CreateAdminClub, int>
    {
        public async Task<int> Handle(CreateAdminClub request, CancellationToken cancellationToken)
        {
            var club = new Club(
                request.Name,
                request.OpeningHours,
                request.PrimeTimeHours,
                // The usual play modes of the sport (Einzel and Doppel, Pool and Snooker, ...)
                SportDefaults.PlayModes(request.MainSport, request.Country),
                request.BookingGracePeriodInMinutes
            );

            club.SetRegion(request.Country, request.TimeZoneId, request.Currency);
            club.SetMainSport(request.MainSport);
            context.Clubs.Add(club);
            await context.SaveChangesAsync(cancellationToken);

            // A new club tries the basis for 30 days (its own today included); then it is locked until its admin starts the subscription
            var today = ClubRegion.Of(club).Today();
            context.ClubModuleGrants.Add(new ClubModuleGrant(club.Id, ClubModule.Basis, ModuleGrantSource.Trial, today, today.AddDays(TrialDays - 1), null, null));
            await context.SaveChangesAsync(cancellationToken);
            return club.Id;
        }
    }
}

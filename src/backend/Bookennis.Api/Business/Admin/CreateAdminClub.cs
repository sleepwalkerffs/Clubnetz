using Bookennis.Api.Business.Clubs;
using Bookennis.Api.Data;
using Bookennis.Domain.Clubs;
using Bookennis.Domain.Courts;
using Bookennis.Global.Intervals;

namespace Bookennis.Api.Business.Admin;

public record CreateAdminClub(string Name, TimeOnlyInterval OpeningHours, TimeOnlyInterval PrimeTimeHours, int? BookingGracePeriodInMinutes, Domain.User.Country Country = Domain.User.Country.Austria, string TimeZoneId = ClubTimeZone.DefaultId, string Currency = Club.DefaultCurrency, Sport MainSport = Sport.Tennis) : ICommand<int>
{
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
            return club.Id;
        }
    }
}

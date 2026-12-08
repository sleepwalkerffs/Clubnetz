using Bookennis.Api.Business.Clubs;
using Bookennis.Api.Data;
using Bookennis.Domain.Clubs;
using Bookennis.Domain.Courts;
using Bookennis.Global.Intervals;

namespace Bookennis.Api.Business.Admin;

/// <summary>The platform administrator creates a club; it gets a trial of the basis for <see cref="TrialDays"/> days (<see cref="ClubCreation"/>).</summary>
public record CreateAdminClub(string Name, TimeOnlyInterval OpeningHours, TimeOnlyInterval PrimeTimeHours, int? BookingGracePeriodInMinutes, Domain.User.Country Country = Domain.User.Country.Austria, string TimeZoneId = ClubTimeZone.DefaultId, string Currency = Club.DefaultCurrency, Sport MainSport = Sport.Tennis) : ICommand<int>
{
    public const int TrialDays = ClubCreation.TrialDays;

    public class Handler(AppDbContext context) : IRequestHandler<CreateAdminClub, int>
    {
        public async Task<int> Handle(CreateAdminClub request, CancellationToken cancellationToken)
        {
            var (club, _) = await ClubCreation.Create(context, request.Name, request.OpeningHours, request.PrimeTimeHours, request.BookingGracePeriodInMinutes,
                request.Country, request.TimeZoneId, request.Currency, request.MainSport, cancellationToken);
            return club.Id;
        }
    }
}

using Bookennis.Api.Data;
using Fusonic.Extensions.EntityFrameworkCore;
using Bookennis.Domain.Courts;
using Microsoft.EntityFrameworkCore;

namespace Bookennis.Api.Business.Admin;

public record AdminAddCourt(int ClubId, string Name, string Alias, int SortOrder) : ICommand
{
    public class Handler(AppDbContext context) : IRequestHandler<AdminAddCourt>
    {
        public async Task<Unit> Handle(AdminAddCourt request, CancellationToken cancellationToken)
        {
            // Like AddCourt: for the club's main sport, indoors when that sport is played indoors
            var mainSport = await context.Clubs.IgnoreQueryFilters().Where(c => c.Id == request.ClubId).Select(c => c.MainSport).SingleRequiredAsync(cancellationToken);
            var court = new Court(request.ClubId, request.Name, request.Alias, request.SortOrder);
            court.SetSport(mainSport);
            court.SetIndoor(mainSport.IsIndoorSport());
            context.Courts.Add(court);
            await context.SaveChangesAsync(cancellationToken);
            return default;
        }
    }
}

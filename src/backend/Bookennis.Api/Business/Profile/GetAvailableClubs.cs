using Bookennis.Api.Business.Clubs;
using Bookennis.Api.Data;
using Bookennis.Shared.Controller.Profile;
using Microsoft.EntityFrameworkCore;

namespace Bookennis.Api.Business.Profile;

public record GetAvailableClubs : IQuery<GetAvailableClubsResult>
{
    public class Handler(AppDbContext context) : IRequestHandler<GetAvailableClubs, GetAvailableClubsResult>
    {
        public async Task<GetAvailableClubsResult> Handle(GetAvailableClubs request, CancellationToken cancellationToken)
        {
            var clubs = await context.Clubs
                .IgnoreQueryFilters()
                // A club a platform administrator deactivated is not offered to join
                .Where(c => c.DeactivatedAt == null)
                .OrderBy(c => c.Name)
                .Select(c => new
                {
                    c.Id,
                    c.Name,
                    LogoUpdatedAt = context.ClubLogos.Where(l => l.ClubId == c.Id).Select(l => (DateTimeOffset?)l.UpdatedAt).FirstOrDefault(),
                })
                .ToListAsync(cancellationToken);

            return new GetAvailableClubsResult { Clubs = clubs.ConvertAll(c => new AvailableClubDto { Id = c.Id, Name = c.Name, LogoUrl = ClubLogoUrl.For(c.Id, c.LogoUpdatedAt) }) };
        }
    }
}

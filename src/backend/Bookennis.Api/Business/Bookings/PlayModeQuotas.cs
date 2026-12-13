using Bookennis.Api.Business.Clubs;
using Bookennis.Api.Data;
using Bookennis.Domain.Clubs;
using Bookennis.Domain.Members;
using Bookennis.Shared.Controller.Statistics;
using Microsoft.EntityFrameworkCore;

namespace Bookennis.Api.Business.Bookings;

/// <summary>
/// How many bookings of the play modes with a limit per season (<c>MaxBookingsPerSeason</c>) the signed-in member has used in the season
/// that is active today; empty without an active season or limited play modes the member may book. A booking limit is the basis: no module.
/// </summary>
public record GetMyPlayModeQuotas(int UserId, int ClubId) : IQuery<List<PlayModeQuotaEntry>>
{
    public class Handler(AppDbContext context) : IRequestHandler<GetMyPlayModeQuotas, List<PlayModeQuotaEntry>>
    {
        public async Task<List<PlayModeQuotaEntry>> Handle(GetMyPlayModeQuotas request, CancellationToken cancellationToken)
        {
            var region = await context.GetClubRegion(request.ClubId, cancellationToken);
            var today = region.Today();
            var season = await context.Seasons
                .Where(s => s.ClubId == request.ClubId && s.Period.From <= today && today <= s.Period.To)
                .OrderByDescending(s => s.Period.From)
                .FirstOrDefaultAsync(cancellationToken);
            if (season is null)
                return [];

            var quotas = await PlayModeQuotas.ForSeasons(context, region, request.UserId, request.ClubId, [season], cancellationToken);
            return quotas[season.Id];
        }
    }
}

/// <summary>The play mode quotas of a member per season: the statistics show them for every season, My Club for the active one.</summary>
public static class PlayModeQuotas
{
    public static async Task<Dictionary<int, List<PlayModeQuotaEntry>>> ForSeasons(
        AppDbContext context, ClubRegion region, int userId, int clubId, IReadOnlyCollection<Season> seasons, CancellationToken cancellationToken)
    {
        var member = await context.Set<Member>()
            .IgnoreQueryFilters()
            .Where(m => m.UserId == userId && m.ClubId == clubId)
            .OrderBy(m => m.MemberType)
            .FirstOrDefaultAsync(cancellationToken);
        if (member is null)
            return seasons.ToDictionary(s => s.Id, _ => new List<PlayModeQuotaEntry>());

        // The limited play modes the member may book (an admin all of them)
        var limitedPlayModes = await context.PlayModes
            .Where(pm => pm.ClubId == clubId && pm.MaxBookingsPerSeason.HasValue)
            .ToListAsync(cancellationToken);
        var roles = member.UserRoles;
        var accessible = (roles.Contains(MemberRole.Admin) ? limitedPlayModes : limitedPlayModes.Where(pm => pm.AllowedRoles.Any(r => roles.Contains(r))))
            .Select(pm => (PlayModeId: pm.Id, pm.Name, Max: pm.MaxBookingsPerSeason!.Value))
            .ToList();

        List<(int PlayModeId, DateOnly Date)> bookings = [];
        if (accessible.Count > 0)
        {
            var playModeIds = accessible.Select(pm => pm.PlayModeId).ToList();
            var memberId = member.Id;
            var rows = await context.BookingPlayers
                .Where(bp => bp.MemberId == memberId && playModeIds.Contains(bp.Booking.PlayModeId))
                // Team practice doesn't use up the quota (like the limits in BookingContextBuilder)
                .Where(bp => bp.Booking.TeamId == null)
                .Select(bp => new { bp.Booking.PlayModeId, bp.Booking.Interval.From })
                .ToListAsync(cancellationToken);
            bookings = rows.Select(x => (x.PlayModeId, region.LocalDate(x.From))).ToList();
        }

        return seasons.ToDictionary(
            s => s.Id,
            s => accessible
                .Select(pm => new PlayModeQuotaEntry
                {
                    PlayModeName = pm.Name,
                    MaxBookingsPerSeason = pm.Max,
                    UsedBookings = bookings.Count(b => b.PlayModeId == pm.PlayModeId && b.Date >= s.Period.From && b.Date <= s.Period.To),
                })
                .ToList());
    }
}

using Bookennis.Api.Data;
using Bookennis.Domain.Clubs;
using Bookennis.Domain.Members;
using Fusonic.Extensions.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;

namespace Bookennis.Api.Business.Clubs;

public record AddPlayMode(string Name, MemberRole[] AllowedRoles, int ColorArgb, int? FixedPlayerCount, bool IsChargingBookingSubscription, TimeSpan? FixedDuration, bool CanOverbook, bool CommentAllowed, int? MaxBookingsPerSeason = null, bool AllowRecurring = false, int[]? CourtIds = null, bool? CountsInStatistics = null, bool? CountsForRanking = null) : ICommand
{
    public class Handler(AppDbContext context) : IRequestHandler<AddPlayMode>
    {
        public async Task<Unit> Handle(AddPlayMode request, CancellationToken cancellationToken)
        {
            var club = await context.Clubs.Include(c => c.PlayModes).SingleRequiredAsync(cancellationToken);

            await PlayModeCourts.EnsureCourtsOfClub(context, club.Id, request.CourtIds, cancellationToken);

            var playMode = club.AddPlayMode(new Club.PlayModeDto(
                request.AllowedRoles,
                System.Drawing.Color.FromArgb(request.ColorArgb),
                request.FixedPlayerCount,
                request.IsChargingBookingSubscription,
                request.Name,
                request.FixedDuration,
                request.CanOverbook,
                request.CommentAllowed,
                request.MaxBookingsPerSeason,
                request.AllowRecurring,
                request.CountsInStatistics,
                request.CountsForRanking));
            playMode.RestrictToCourts(request.CourtIds ?? []);

            await context.SaveChangesAsync(cancellationToken);
            return default;
        }
    }
}

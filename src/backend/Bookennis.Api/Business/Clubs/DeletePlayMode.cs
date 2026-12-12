using Bookennis.Api.Data;
using Bookennis.Domain.Exceptions;
using Fusonic.Extensions.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;

namespace Bookennis.Api.Business.Clubs;

public record DeletePlayMode(int PlayModeId) : ICommand
{
    public enum ErrorCode
    {
        /// <summary>Teams practice with the play mode (<c>TeamPracticeWindow.PlayModeId</c>): their practice time has to be changed first.</summary>
        PlayModeUsedForTeamPractice = 0,

        /// <summary>
        /// Bookings (also past ones) or a recurring series use the play mode: the foreign keys would delete them with it, and with them
        /// the history, the statistics and the booking of bought slots. Such a play mode is limited to the role Admin instead.
        /// </summary>
        PlayModeHasBookings = 1,
    }

    public class Handler(AppDbContext context) : IRequestHandler<DeletePlayMode>
    {
        public async Task<Unit> Handle(DeletePlayMode request, CancellationToken cancellationToken)
        {
            var club = await context.Clubs.Include(c => c.PlayModes).SingleRequiredAsync(cancellationToken);

            if (await context.TeamPracticeWindows.AnyAsync(w => w.PlayModeId == request.PlayModeId, cancellationToken))
                throw new PreconditionException(ErrorCode.PlayModeUsedForTeamPractice, "Teams practice with this play mode");

            // Every filter ignored: the foreign keys would delete these rows with the play mode
            var isUsed = await context.Bookings.IgnoreQueryFilters().AnyAsync(b => b.ClubId == club.Id && b.PlayModeId == request.PlayModeId, cancellationToken)
                         || await context.RecurringBookingSeries.IgnoreQueryFilters().AnyAsync(s => s.ClubId == club.Id && s.PlayModeId == request.PlayModeId, cancellationToken);
            if (isUsed)
                throw new PreconditionException(ErrorCode.PlayModeHasBookings, $"Play mode {request.PlayModeId} has bookings.");

            club.RemovePlayMode(request.PlayModeId);
            await Permissions.PermissionGrantCleanup.RemoveForResource(context, club.Id, Bookennis.Domain.Permissions.PermissionResourceType.PlayMode, request.PlayModeId, cancellationToken);
            await context.SaveChangesAsync(cancellationToken);
            return default;
        }
    }
}

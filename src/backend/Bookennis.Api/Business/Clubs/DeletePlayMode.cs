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
    }

    public class Handler(AppDbContext context) : IRequestHandler<DeletePlayMode>
    {
        public async Task<Unit> Handle(DeletePlayMode request, CancellationToken cancellationToken)
        {
            var club = await context.Clubs.Include(c => c.PlayModes).SingleRequiredAsync(cancellationToken);

            if (await context.TeamPracticeWindows.AnyAsync(w => w.PlayModeId == request.PlayModeId, cancellationToken))
                throw new PreconditionException(ErrorCode.PlayModeUsedForTeamPractice, "Teams practice with this play mode");

            club.RemovePlayMode(request.PlayModeId);
            await Permissions.PermissionGrantCleanup.RemoveForResource(context, club.Id, Bookennis.Domain.Permissions.PermissionResourceType.PlayMode, request.PlayModeId, cancellationToken);
            await context.SaveChangesAsync(cancellationToken);
            return default;
        }
    }
}

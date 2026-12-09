using Bookennis.Api.Data;
using Bookennis.Api.Infrastructure.Audit;
using Microsoft.EntityFrameworkCore;

namespace Bookennis.Api.Business.Admin;

/// <summary>
/// A platform administrator deactivates a club or activates it again. A deactivated club (<see cref="Domain.Clubs.Club.DeactivatedAt"/>)
/// is not listed to join, its members, admins and API keys get 412 <see cref="ClubDeactivationErrorCode.ClubDeactivated"/> on every club
/// endpoint but the club profile (<see cref="Billing.ClubModuleFilter"/>), and the reminders and the weather skip it. Its data and its
/// billing stay as they are; platform administrators still open it in support mode.
/// </summary>
[SecurityAudit]
public record SetAdminClubDeactivated(int ClubId, bool Deactivated) : ICommand
{
    public class Handler(AppDbContext context) : IRequestHandler<SetAdminClubDeactivated>
    {
        public async Task<Unit> Handle(SetAdminClubDeactivated request, CancellationToken cancellationToken)
        {
            var club = await context.Clubs.IgnoreQueryFilters().SingleOrDefaultAsync(c => c.Id == request.ClubId, cancellationToken)
                       ?? throw new Fusonic.Extensions.Common.Entities.EntityNotFoundException(typeof(Domain.Clubs.Club), request.ClubId);

            if (request.Deactivated)
                club.Deactivate();
            else
                club.Activate();

            await context.SaveChangesAsync(cancellationToken);
            return default;
        }
    }
}

public enum ClubDeactivationErrorCode
{
    /// <summary>A platform administrator deactivated the club: nobody but them uses it until it is activated again.</summary>
    ClubDeactivated = 0,
}

/// <summary>The endpoint answers for a deactivated club too: what the app needs to show that the club is deactivated (the club profile).</summary>
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Method)]
public sealed class AllowWhenDeactivatedAttribute : Attribute;

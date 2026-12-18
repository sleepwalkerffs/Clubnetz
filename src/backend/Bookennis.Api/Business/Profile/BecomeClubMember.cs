using System.ComponentModel.DataAnnotations;
using Bookennis.Api.Data;
using Bookennis.Api.Infrastructure.Exceptions;
using Bookennis.Api.Infrastructure.User;
using Bookennis.Domain.Members;
using Fusonic.Extensions.Common.Security;
using Fusonic.Extensions.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;

namespace Bookennis.Api.Business.Profile;

public record BecomeClubMember([Required] int ClubId) : ICommand
{
    public class Handler(AppDbContext context, IUserAccessor userAccessor) : IRequestHandler<BecomeClubMember>
    {
        public async Task<Unit> Handle(BecomeClubMember request, CancellationToken cancellationToken)
        {
            if (!userAccessor.TryGetUserId(out var id))
                throw new AuthorizationFailedException();

            var user = await context.Users.SingleRequiredAsync(x => x.Id == id, cancellationToken);
            var club = await context.Clubs.IgnoreQueryFilters().Where(c => c.Id == request.ClubId).Select(c => new { c.DeactivatedAt }).SingleOrDefaultAsync(cancellationToken)
                       ?? throw new Fusonic.Extensions.Common.Entities.EntityNotFoundException(typeof(Domain.Clubs.Club), request.ClubId);
            if (club.DeactivatedAt is not null)
                throw new Domain.Exceptions.PreconditionException(Admin.ClubDeactivationErrorCode.ClubDeactivated, "The club is deactivated.");
            // A former guest may have a GuestMember of historic bookings: that is no membership, they join like everybody else
            if (await context.Set<Member>().AnyAsync(member => member.UserId == user.Id && member.ClubId == request.ClubId && member.MemberType == MemberType.ClubMember, cancellationToken))
                return default;

            var member = new ClubMember(user.Id, request.ClubId, [MemberRole.User]);
            context.Add(member);
            // The club invited the person with a member import: the invitation is answered
            context.ClubJoinInvitations.RemoveRange(await context.ClubJoinInvitations.IgnoreQueryFilters()
                .Where(i => i.ClubId == request.ClubId && i.UserId == user.Id)
                .ToListAsync(cancellationToken));
            await context.SaveChangesAsync(cancellationToken);

            return default;
        }
    }
}

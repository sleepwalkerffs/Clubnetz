using Bookennis.Api.Business.Members;
using Bookennis.Api.Data;
using Bookennis.Api.Infrastructure.Audit;
using Bookennis.Domain.Exceptions;
using Bookennis.Domain.Members;
using Fusonic.Extensions.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;

namespace Bookennis.Api.Business.Admin;

[SecurityAudit]
public record AdminUpdateClubMember(int ClubId, int MemberId, MemberRole[] Roles, int[] AllowedSeasonIds, int BookingsPerWeek) : ICommand
{
    public class Handler(AppDbContext context) : IRequestHandler<AdminUpdateClubMember>
    {
        public async Task<Unit> Handle(AdminUpdateClubMember request, CancellationToken cancellationToken)
        {
            var member = await context.ClubMembers.SingleRequiredAsync(m => m.Id == request.MemberId && m.ClubId == request.ClubId, cancellationToken);

            // Like UpdateMemberRoles: the last admin keeps the role, otherwise nobody could manage the club any more
            if (member.UserRoles.Contains(MemberRole.Admin) && !request.Roles.Contains(MemberRole.Admin))
            {
                await context.LockClubAdmins(member.ClubId, cancellationToken);
                var otherAdminExists = await context.ClubMembers.IgnoreQueryFilters()
                    .AnyAsync(m => m.ClubId == member.ClubId && m.Id != member.Id && m.UserRoles.Contains(MemberRole.Admin), cancellationToken);
                if (!otherAdminExists)
                    throw new PreconditionException(UpdateMemberRoles.ErrorCode.LastAdminCannotBeRemoved, "The last admin of the club can't give up the admin role.");
            }

            member.UpdateRoles(request.Roles);
            member.Update(request.BookingsPerWeek);

            var existingSeasonLinks = await context.MemberSeasons
                .Where(ms => ms.MemberId == request.MemberId)
                .ToListAsync(cancellationToken);

            var toRemove = existingSeasonLinks.Where(ms => !request.AllowedSeasonIds.Contains(ms.SeasonId)).ToList();
            // Only seasons of this club: there is no tenant filter on the admin routes
            var seasonIdsOfClub = await context.Seasons.IgnoreQueryFilters()
                .Where(s => s.ClubId == request.ClubId && request.AllowedSeasonIds.Contains(s.Id))
                .Select(s => s.Id)
                .ToListAsync(cancellationToken);
            var toAdd = seasonIdsOfClub
                .Where(sid => existingSeasonLinks.All(ms => ms.SeasonId != sid))
                .Select(sid => new MemberSeason(request.MemberId, sid))
                .ToList();

            context.MemberSeasons.RemoveRange(toRemove);
            context.MemberSeasons.AddRange(toAdd);

            await context.SaveChangesAsync(cancellationToken);
            return default;
        }
    }
}

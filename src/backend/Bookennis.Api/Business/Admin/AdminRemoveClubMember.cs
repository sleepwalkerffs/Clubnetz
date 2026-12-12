using Bookennis.Api.Business.Members;
using Bookennis.Api.Data;
using Bookennis.Api.Infrastructure.Audit;
using Bookennis.Domain.Exceptions;
using Bookennis.Domain.Members;
using Microsoft.EntityFrameworkCore;

namespace Bookennis.Api.Business.Admin;

/// <summary>
/// The platform administrator takes a member out of a club. Like leaving a club it goes through <see cref="MemberRemoval"/> (family links
/// have no foreign key, empty upcoming bookings would block the courts) and the club keeps at least one admin.
/// </summary>
[SecurityAudit]
public record AdminRemoveClubMember(int ClubId, int MemberId) : ICommand
{
    public enum ErrorCode
    {
        LastClubAdmin = 0,
    }

    public class Handler(AppDbContext context) : IRequestHandler<AdminRemoveClubMember>
    {
        public async Task<Unit> Handle(AdminRemoveClubMember request, CancellationToken cancellationToken)
        {
            var member = await context.ClubMembers.IgnoreQueryFilters().SingleOrDefaultAsync(m => m.Id == request.MemberId && m.ClubId == request.ClubId, cancellationToken)
                ?? throw new Fusonic.Extensions.Common.Entities.EntityNotFoundException(typeof(ClubMember), request.MemberId);

            if (await MemberRemoval.FindClubLosingItsLastAdmin(context, [member.Id], cancellationToken) is { } clubName)
                throw new PreconditionException(ErrorCode.LastClubAdmin, [clubName], $"The member is the last admin of the club {clubName}.");

            await MemberRemoval.PrepareRemoval(context, [member.Id], cancellationToken);
            context.ClubMembers.Remove(member);
            await context.SaveChangesAsync(cancellationToken);
            return default;
        }
    }
}

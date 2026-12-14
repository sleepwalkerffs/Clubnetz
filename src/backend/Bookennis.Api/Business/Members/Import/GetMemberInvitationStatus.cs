using Bookennis.Api.Data;
using Bookennis.Shared.Controller.Members;
using Microsoft.EntityFrameworkCore;

namespace Bookennis.Api.Business.Members.Import;

/// <summary>
/// How many people the club imported can't use the club yet - members without a password and people invited to join (one number:
/// the club is not told who has an account) - and how many of them were never sent an invitation.
/// </summary>
public record GetMemberInvitationStatus(int ClubId) : IQuery<MemberInvitationStatus>
{
    public class Handler(AppDbContext context) : IRequestHandler<GetMemberInvitationStatus, MemberInvitationStatus>
    {
        public async Task<MemberInvitationStatus> Handle(GetMemberInvitationStatus request, CancellationToken cancellationToken)
        {
            var members = await MemberInvitations.WithoutLogin(context, request.ClubId).Select(m => m.InvitedAt).ToListAsync(cancellationToken);
            var joins = await MemberInvitations.OpenJoinInvitations(context, request.ClubId, sendable: false).Select(i => i.InvitedAt).ToListAsync(cancellationToken);
            var all = members.Concat(joins).ToList();

            var lastMemberInvitation = await context.ClubMembers.Where(m => m.ClubId == request.ClubId).MaxAsync(m => m.InvitedAt, cancellationToken);
            var lastJoinInvitation = await context.ClubJoinInvitations.Where(i => i.ClubId == request.ClubId).MaxAsync(i => i.InvitedAt, cancellationToken);
            DateTimeOffset?[] last = [lastMemberInvitation, lastJoinInvitation];

            return new MemberInvitationStatus(all.Count, all.Count(i => i is null), last.Max());
        }
    }
}

using Bookennis.Api.Data;
using Bookennis.Shared.Controller.Members;
using Microsoft.EntityFrameworkCore;

namespace Bookennis.Api.Business.Members.Import;

/// <summary>
/// Where the invitations of the people the club imported stand: members without a password and people invited to join, counted together
/// (the club is not told who has an account).
/// </summary>
public record GetMemberInvitationStatus(int ClubId, DateTimeOffset Now) : IQuery<MemberInvitationStatus>
{
    public class Handler(AppDbContext context) : IRequestHandler<GetMemberInvitationStatus, MemberInvitationStatus>
    {
        public async Task<MemberInvitationStatus> Handle(GetMemberInvitationStatus request, CancellationToken cancellationToken)
        {
            var members = await MemberInvitations.WithoutLogin(context, request.ClubId)
                .Select(m => new { m.InvitedAt, m.InvitationCount }).ToListAsync(cancellationToken);
            var joins = await MemberInvitations.OpenJoinInvitations(context, request.ClubId, sendable: false)
                .Select(i => new { i.InvitedAt, i.InvitationCount }).ToListAsync(cancellationToken);
            var all = members.Concat(joins).ToList();

            var invited = all.Where(i => i.InvitedAt is not null).ToList();
            var due = invited.Count(i => MemberInvitations.ReminderDue(i.InvitedAt, i.InvitationCount, request.Now));
            var nextReminder = due > 0
                ? null
                : invited.Where(i => i.InvitationCount < MemberInvitations.MaxInvitations).Select(i => i.InvitedAt + MemberInvitations.ResendAfter).Min();

            return new MemberInvitationStatus(all.Count - invited.Count, invited.Count, due, nextReminder);
        }
    }
}

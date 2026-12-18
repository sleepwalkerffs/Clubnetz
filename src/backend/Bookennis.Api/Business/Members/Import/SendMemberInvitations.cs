using Bookennis.Api.Data;
using Bookennis.Shared.Controller.Members;
using Microsoft.EntityFrameworkCore;

namespace Bookennis.Api.Business.Members.Import;

/// <summary>
/// Invites the people the club imported who can't use the club yet: members without a password (<see cref="MemberInvitations.WithoutLogin"/>)
/// to set it, people with an account (<see cref="MemberInvitations.OpenJoinInvitations"/>) to join. Those never invited, or with
/// <see cref="Reminders"/> only those due for a reminder (<see cref="MemberInvitations.ReminderDue"/>). The emails go out in
/// <see cref="SendMemberInvitationBatch"/> jobs.
/// </summary>
public record SendMemberInvitations(int ClubId, bool Reminders, DateTimeOffset Now) : ICommand<SendMemberInvitationsResult>
{
    public class Handler(AppDbContext context, IMediator mediator) : IRequestHandler<SendMemberInvitations, SendMemberInvitationsResult>
    {
        public async Task<SendMemberInvitationsResult> Handle(SendMemberInvitations request, CancellationToken cancellationToken)
        {
            var resendBefore = request.Now - MemberInvitations.ResendAfter;
            // The same rule as MemberInvitations.ReminderDue, written out so EF can translate it
            var members = await MemberInvitations.WithoutLogin(context, request.ClubId)
                .Where(m => request.Reminders ? m.InvitedAt != null && m.InvitedAt <= resendBefore && m.InvitationCount < MemberInvitations.MaxInvitations : m.InvitedAt == null)
                .OrderBy(m => m.Id)
                .ToListAsync(cancellationToken);
            var joins = await MemberInvitations.OpenJoinInvitations(context, request.ClubId)
                .Where(i => request.Reminders ? i.InvitedAt != null && i.InvitedAt <= resendBefore && i.InvitationCount < MemberInvitations.MaxInvitations : i.InvitedAt == null)
                .OrderBy(i => i.Id)
                .ToListAsync(cancellationToken);

            foreach (var member in members)
                member.MarkInvited(request.Now);
            foreach (var join in joins)
                join.MarkInvited(request.Now);
            await context.SaveChangesAsync(cancellationToken);

            foreach (var batch in members.Select(m => m.Id).Chunk(MemberInvitations.BatchSize))
                await mediator.Send(new SendMemberInvitationBatch(request.ClubId, batch, []), cancellationToken);
            foreach (var batch in joins.Select(i => i.Id).Chunk(MemberInvitations.BatchSize))
                await mediator.Send(new SendMemberInvitationBatch(request.ClubId, [], batch), cancellationToken);

            return new SendMemberInvitationsResult(members.Count + joins.Count);
        }
    }
}

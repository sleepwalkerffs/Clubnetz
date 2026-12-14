using Bookennis.Api.Data;
using Bookennis.Shared.Controller.Members;
using Microsoft.EntityFrameworkCore;

namespace Bookennis.Api.Business.Members.Import;

/// <summary>
/// Invites the people the club imported who can't use the club yet: members without a password (<see cref="MemberInvitations.WithoutLogin"/>)
/// to set it, people with an account (<see cref="MemberInvitations.OpenJoinInvitations"/>) to join. Those never invited, with
/// <see cref="IncludeInvited"/> also those invited before (not within <see cref="MemberInvitations.ResendAfter"/>, at most
/// <see cref="MemberInvitations.MaxInvitations"/> times). The emails go out in
/// <see cref="SendMemberInvitationBatch"/> jobs.
/// </summary>
public record SendMemberInvitations(int ClubId, bool IncludeInvited, DateTimeOffset Now) : ICommand<SendMemberInvitationsResult>
{
    public class Handler(AppDbContext context, IMediator mediator) : IRequestHandler<SendMemberInvitations, SendMemberInvitationsResult>
    {
        public async Task<SendMemberInvitationsResult> Handle(SendMemberInvitations request, CancellationToken cancellationToken)
        {
            var resendBefore = request.Now - MemberInvitations.ResendAfter;
            var members = await MemberInvitations.WithoutLogin(context, request.ClubId)
                .Where(m => m.InvitedAt == null || (request.IncludeInvited && m.InvitedAt < resendBefore && m.InvitationCount < MemberInvitations.MaxInvitations))
                .OrderBy(m => m.Id)
                .ToListAsync(cancellationToken);
            var joins = await MemberInvitations.OpenJoinInvitations(context, request.ClubId)
                .Where(i => i.InvitedAt == null || (request.IncludeInvited && i.InvitedAt < resendBefore && i.InvitationCount < MemberInvitations.MaxInvitations))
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

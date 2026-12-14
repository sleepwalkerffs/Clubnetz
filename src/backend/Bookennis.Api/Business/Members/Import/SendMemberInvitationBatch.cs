using Bookennis.Api.Business.ClubEmails;
using Bookennis.Api.Business.ClubEmails.EmailViewModels;
using Bookennis.Api.Config;
using Bookennis.Api.Data;
using Bookennis.Api.Infrastructure.Identity;
using Bookennis.Domain.Clubs.EmailTemplates;
using Bookennis.Domain.User;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.EntityFrameworkCore;

namespace Bookennis.Api.Business.Members.Import;

/// <summary>
/// Sends the club's invitations to a batch: <see cref="ClubEmailType.MemberInvitation"/> to members without a password (the link's token
/// is made here, in the job, so it is never stored with the job, and goes into a button of the platform, never into the club's template) and <see cref="ClubEmailType.ClubJoinInvitation"/> to people with an
/// account. Members who set a password and people who joined in the meantime are left out.
/// </summary>
public record SendMemberInvitationBatch(int ClubId, int[] MemberIds, int[] JoinInvitationIds) : ICommand
{
    [OutOfBand]
    public class Handler(AppDbContext context, UserManager<User> userManager, IMediator mediator, AppSettings appSettings) : IRequestHandler<SendMemberInvitationBatch>
    {
        public async Task<Unit> Handle(SendMemberInvitationBatch request, CancellationToken cancellationToken)
        {
            var appUrl = appSettings.AppUri.AbsoluteUri.TrimEnd('/');

            // Background jobs have no tenant, the club is part of the request
            var memberUserIds = await MemberInvitations.WithoutLogin(context, request.ClubId)
                .Where(m => request.MemberIds.Contains(m.Id))
                .Select(m => m.UserId)
                .ToListAsync(cancellationToken);
            foreach (var user in await context.Users.Where(u => memberUserIds.Contains(u.Id)).ToListAsync(cancellationToken))
            {
                var token = await userManager.GenerateUserTokenAsync(user, InvitationTokenProvider.ProviderName, InvitationTokenProvider.Purpose);
                var link = QueryHelpers.AddQueryString($"{appUrl}/account/accept-invitation", new Dictionary<string, string?> { { "email", user.Email }, { "token", token } });
                var member = new MemberVariables(user.FirstName, user.LastName);
                await mediator.Send(
                    new SendClubEmail(request.ClubId, ClubEmailType.MemberInvitation, user.Email!, member.FullName, user.Language,
                        new MemberInvitationEmailVariables(member, user.Email!),
                        Button: new ClubEmailButton(user.Language == Language.English ? "Set my password" : "Passwort festlegen", link)),
                    cancellationToken);
            }

            var joinUserIds = await MemberInvitations.OpenJoinInvitations(context, request.ClubId)
                .Where(i => request.JoinInvitationIds.Contains(i.Id))
                .Select(i => i.UserId)
                .ToListAsync(cancellationToken);
            foreach (var user in await context.Users.Where(u => joinUserIds.Contains(u.Id)).ToListAsync(cancellationToken))
            {
                var member = new MemberVariables(user.FirstName, user.LastName);
                await mediator.Send(
                    new SendClubEmail(request.ClubId, ClubEmailType.ClubJoinInvitation, user.Email!, member.FullName, user.Language,
                        new ClubJoinInvitationEmailVariables(member, user.Email!, $"{appUrl}/join-club/{request.ClubId}")),
                    cancellationToken);
            }

            return default;
        }
    }
}

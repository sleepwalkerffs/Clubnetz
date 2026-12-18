using Bookennis.Api.Infrastructure.Audit;
using Bookennis.Api.Infrastructure.Identity;
using Bookennis.Domain.Exceptions;
using Bookennis.Domain.User;
using Microsoft.AspNetCore.Identity;

namespace Bookennis.Api.Business.Account;

/// <summary>
/// A member the club imported sets the first password with the link of the club's invitation (<see cref="Members.Import.SendMemberInvitationBatch"/>)
/// and accepts the privacy policy, which nobody asked when the club created the account. Like <see cref="ResetPassword"/> it confirms the
/// email address. Setting the password changes the security stamp, so the link works once.
/// </summary>
[SecurityAudit]
public record AcceptInvitation(string Email, string Token, string NewPassword, bool AcceptPrivacyPolicy) : ICommand
{
    public enum Error
    {
        IdentityError,
    }

    public class Handler(UserManager<User> userManager, IAuditContext auditContext) : IRequestHandler<AcceptInvitation>
    {
        public async Task<Unit> Handle(AcceptInvitation request, CancellationToken cancellationToken)
        {
            if (!request.AcceptPrivacyPolicy)
                throw new PreconditionException(RegisterUser.ErrorCode.PrivacyPolicyNotAccepted, "The privacy policy has to be accepted.");

            // An unknown email, an account that has a password already and a wrong or expired token all look the same
            var user = await userManager.FindByEmailAsync(request.Email);
            if (user is null || user.PasswordHash is not null || user.IsBelongingToUser
                || !await userManager.VerifyUserTokenAsync(user, InvitationTokenProvider.ProviderName, InvitationTokenProvider.Purpose, request.Token))
                throw InvalidToken();

            auditContext.SetSubject(user.Id, user.FullName);

            var result = await userManager.AddPasswordAsync(user, request.NewPassword);
            if (!result.Succeeded)
                throw new PreconditionException(Error.IdentityError, result.Errors.Select(x => x.Code).ToArray(), "The password could not be set.");

            // The link came by email
            user.EmailConfirmed = true;
            user.AcceptPrivacyPolicy();
            await userManager.UpdateAsync(user);
            await userManager.ResetAccessFailedCountAsync(user);
            await userManager.SetLockoutEndDateAsync(user, null);

            return default;
        }

        private static PreconditionException InvalidToken()
            => new(Error.IdentityError, [nameof(IdentityErrorDescriber.InvalidToken)], "The invitation link is not valid.");
    }
}

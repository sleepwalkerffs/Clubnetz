using Bookennis.Api.Business.Account;
using System.ComponentModel.DataAnnotations;
using Bookennis.Api.Business.Shared;
using Bookennis.Api.Infrastructure.Exceptions;
using Bookennis.Api.Infrastructure.User;
using Bookennis.Domain.Exceptions;
using Bookennis.Domain.User;
using Fusonic.Extensions.Common.Security;
using Microsoft.AspNetCore.Identity;
using Bookennis.Api.Infrastructure.Audit;

namespace Bookennis.Api.Business.Profile;

[SecurityAudit]
public record ChangePassword([Required] string CurrentPassword, [Required] string NewPassword) : ICommand
{
    public class Handler(UserManager<User> userManager, SignInManager<User> signInManager, IUserAccessor userAccessor, IFailedPasswordAttempts failedAttempts) : IRequestHandler<ChangePassword>
    {
        public async Task<Unit> Handle(ChangePassword request, CancellationToken cancellationToken)
        {
            if (!userAccessor.TryGetUserId(out var userId))
                throw new AuthorizationFailedException();

            var user = await userManager.FindByIdAsync(userId.ToString())
                ?? throw new AuthorizationFailedException();

            // ChangePasswordAsync checks the current password without counting failures: checked here first, so a taken over session
            // can't guess the password without running into the lockout (like the email change and the account deletion). A locked
            // account is refused by the check; a wrong password is counted by failedAttempts.
            var passwordCheck = await signInManager.CheckPasswordSignInAsync(user, request.CurrentPassword, lockoutOnFailure: false);
            if (passwordCheck.IsLockedOut)
                throw new PreconditionException(AccountErrorCode.IdentityError, ["LockedOut"], "The account is locked out.");
            if (!passwordCheck.Succeeded)
            {
                // Counted outside the transaction of the command, which the exception rolls back (see IFailedPasswordAttempts)
                await failedAttempts.RecordAsync(user.Id, signInManager.Options.Lockout);
                throw new PreconditionException(AccountErrorCode.IdentityError, [nameof(IdentityErrorDescriber.PasswordMismatch)], "The password is incorrect.");
            }

            var result = await userManager.ChangePasswordAsync(user, request.CurrentPassword, request.NewPassword);
            if (!result.Succeeded)
                throw new PreconditionException(AccountErrorCode.IdentityError, result.Errors.Select(x => x.Code).ToArray(), "Error when changing the password.");

            // The security stamp changed, so the current cookie has to be renewed to keep the user signed in
            await signInManager.RefreshSignInAsync(user);

            return default;
        }
    }
}

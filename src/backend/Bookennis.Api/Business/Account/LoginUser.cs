using System.ComponentModel.DataAnnotations;
using Bookennis.Domain.Exceptions;
using Bookennis.Domain.User;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Identity;
using Bookennis.Api.Infrastructure.Audit;

namespace Bookennis.Api.Business.Account;

/// <summary>
/// Signs the user in. Failed attempts count towards the account lockout (see <c>IdentityAndAuthenticationConfiguration</c>).
/// An unknown email and a wrong password both answer with <see cref="ErrorCode.InvalidCredentials"/>, so the login can't be used to find
/// out which email addresses are registered.
/// </summary>
[SecurityAudit]
public record LoginUser([Required, EmailAddress] string Email, [Required] string Password, [Required] bool RememberMe) : ICommand
{
    public enum ErrorCode
    {
        InvalidCredentials,
        LockedOut,
        NotAllowed,

        /// <summary>A platform administrator blocked the account (<see cref="User.BlockedAt"/>). Only told with the right password.</summary>
        AccountBlocked
    }

    public class Handler(UserManager<User> userManager, SignInManager<User> signInManager, IAuditContext auditContext, IFailedPasswordAttempts failedAttempts) : IRequestHandler<LoginUser>
    {
        public async Task<Unit> Handle(LoginUser request, CancellationToken cancellationToken)
        {
            var user = await userManager.FindByEmailAsync(request.Email) ?? throw InvalidCredentials();
            auditContext.SetSubject(user.Id, user.FullName);
            // A wrong password is counted by failedAttempts: Identity's own count would be rolled back with the exception below
            var result = await signInManager.CheckPasswordSignInAsync(user, request.Password, lockoutOnFailure: false);

            if (result.Succeeded)
            {
                if (user.IsBlocked)
                    throw Blocked();
                await signInManager.SignInAsync(user, new AuthenticationProperties { IsPersistent = request.RememberMe });
                return default;
            }

            if (result.IsLockedOut)
                throw new PreconditionException(ErrorCode.LockedOut, "User is locked out");

            // Identity checks the email confirmation before the password. Only tell the user to confirm the email if the password was
            // right, otherwise this would reveal that the address is registered.
            if (result.IsNotAllowed)
            {
                // Identity checks the confirmation before the lockout and counts no failure here: without this, the password of an
                // unconfirmed account could be guessed without ever locking it
                if (await userManager.IsLockedOutAsync(user))
                    throw new PreconditionException(ErrorCode.LockedOut, "User is locked out");

                if (await userManager.CheckPasswordAsync(user, request.Password))
                    throw user.IsBlocked ? Blocked() : new PreconditionException(ErrorCode.NotAllowed, "User is not allowed");

            }

            await failedAttempts.RecordAsync(user.Id, userManager.Options.Lockout);
            throw InvalidCredentials();
        }

        private static PreconditionException Blocked() => new(ErrorCode.AccountBlocked, "The account is blocked");

        private static PreconditionException InvalidCredentials() => new(ErrorCode.InvalidCredentials, "Invalid email or password");
    }
}

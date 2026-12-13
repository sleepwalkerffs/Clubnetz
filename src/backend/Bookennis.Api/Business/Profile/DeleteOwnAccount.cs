using Bookennis.Api.Business.Account;
using System.ComponentModel.DataAnnotations;
using Bookennis.Api.Business.Members;
using Bookennis.Api.Business.Users;
using Bookennis.Api.Data;
using Bookennis.Api.Infrastructure.Exceptions;
using Bookennis.Api.Infrastructure.User;
using Bookennis.Domain.Exceptions;
using Bookennis.Domain.User;
using Fusonic.Extensions.Common.Security;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Bookennis.Api.Infrastructure.Audit;

namespace Bookennis.Api.Business.Profile;

/// <summary>
/// Lets the current user delete their own account with all personal data (GDPR Art. 17). The current password is required and counts
/// towards the lockout. The user is signed out afterwards.
/// </summary>
[SecurityAudit]
public record DeleteOwnAccount([Required] string CurrentPassword) : ICommand
{
    public enum ErrorCode
    {
        PasswordMismatch,
        LockedOut,
        LastClubAdmin
    }

    public class Handler(AppDbContext context, SignInManager<User> signInManager, IUserAccessor userAccessor, IAuditContext auditContext, IFailedPasswordAttempts failedAttempts) : IRequestHandler<DeleteOwnAccount>
    {
        public async Task<Unit> Handle(DeleteOwnAccount request, CancellationToken cancellationToken)
        {
            if (!userAccessor.TryGetUserId(out var userId))
                throw new AuthorizationFailedException();

            var user = await context.Users.SingleOrDefaultAsync(u => u.Id == userId, cancellationToken)
                ?? throw new AuthorizationFailedException();

            var passwordCheck = await signInManager.CheckPasswordSignInAsync(user, request.CurrentPassword, lockoutOnFailure: false);
            if (passwordCheck.IsLockedOut)
                throw new PreconditionException(ErrorCode.LockedOut, "The account is locked out.");
            if (!passwordCheck.Succeeded)
            {
                // Counted outside the transaction of the command, which the exception rolls back (see IFailedPasswordAttempts)
                await failedAttempts.RecordAsync(user.Id, signInManager.Options.Lockout);
                throw new PreconditionException(ErrorCode.PasswordMismatch, "The password is incorrect.");
            }

            var memberIds = await context.ClubMembers.IgnoreQueryFilters().Where(m => m.UserId == user.Id).Select(m => m.Id).ToListAsync(cancellationToken);
            if (await MemberRemoval.FindClubLosingItsLastAdmin(context, memberIds, cancellationToken) is { } clubName)
                throw new PreconditionException(ErrorCode.LastClubAdmin, [clubName], $"The user is the last admin of the club {clubName}.");

            // The children deleted with the account are pseudonymized too: their rows in the log hold name and birthday
            foreach (var deletedUserId in await UserDeletion.DeleteUser(context, user, cancellationToken))
                auditContext.PseudonymizeAfterCommand(deletedUserId);
            await signInManager.SignOutAsync();

            return default;
        }
    }
}

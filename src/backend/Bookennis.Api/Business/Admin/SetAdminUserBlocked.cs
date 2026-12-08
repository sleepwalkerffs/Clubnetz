using Bookennis.Api.Data;
using Bookennis.Api.Infrastructure.Audit;
using Bookennis.Api.Infrastructure.Identity;
using Bookennis.Domain.Exceptions;
using Bookennis.Domain.User;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;

namespace Bookennis.Api.Business.Admin;

/// <summary>
/// A platform administrator blocks a user or lifts the block. A blocked user can't sign in (<see cref="Account.LoginUser"/>), is signed out
/// on the next request (<see cref="BlockedUsers"/>; the new security stamp ends the sessions on the other instances too) and their club
/// API keys stop working. The user stays a member of their clubs and is not told. Platform administrators come from the configuration
/// and are never blocked.
/// </summary>
[SecurityAudit]
public record SetAdminUserBlocked(int UserId, bool Blocked) : ICommand
{
    public enum ErrorCode
    {
        /// <summary>Platform administrators come from the configuration (<c>Platform__AdministratorEmails</c>); take them out there.</summary>
        PlatformAdministratorCannotBeBlocked = 0,
    }

    public class Handler(AppDbContext context, UserManager<User> userManager, IMemoryCache cache) : IRequestHandler<SetAdminUserBlocked>
    {
        public async Task<Unit> Handle(SetAdminUserBlocked request, CancellationToken cancellationToken)
        {
            var user = await userManager.FindByIdAsync(request.UserId.ToString(System.Globalization.CultureInfo.InvariantCulture))
                       ?? throw new Fusonic.Extensions.Common.Entities.EntityNotFoundException(typeof(User), request.UserId);

            if (request.Blocked)
            {
                var isAdministrator = await context.UserRoles.AnyAsync(r => r.UserId == user.Id && r.RoleId == (int)UserRoles.Administrator, cancellationToken);
                if (isAdministrator)
                    throw new PreconditionException(ErrorCode.PlatformAdministratorCannotBeBlocked, "A platform administrator can't be blocked.");

                user.Block();
                // Ends the sessions also where the block is not known yet (the stamp is checked every 30 minutes)
                await userManager.UpdateSecurityStampAsync(user);
            }
            else
            {
                user.Unblock();
                await userManager.UpdateAsync(user);
            }

            BlockedUsers.Forget(cache, user.Id);
            return default;
        }
    }
}

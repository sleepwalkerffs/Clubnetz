using System.Transactions;
using Bookennis.Api.Data;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace Bookennis.Api.Business.Account;

/// <summary>
/// Counts a wrong password towards the lockout (5 tries, then 15 minutes, see <c>IdentityAndAuthenticationConfiguration</c>).
/// Every command runs in a transaction that a failed command rolls back: Identity's own counting (<c>lockoutOnFailure: true</c>,
/// <see cref="UserManager{TUser}.AccessFailedAsync"/>) would be rolled back with the exception that answers the wrong password, and the
/// account would never be locked. The count is written here with an own <see cref="AppDbContext"/> outside of that transaction, like
/// the audit log. Check the password with <c>lockoutOnFailure: false</c> and call this when it was wrong: a locked account is still
/// refused by the check.
/// </summary>
public interface IFailedPasswordAttempts
{
    public Task RecordAsync(int userId, LockoutOptions lockout);
}

public sealed class FailedPasswordAttempts(DbContextOptions<AppDbContext> options) : IFailedPasswordAttempts
{
    public async Task RecordAsync(int userId, LockoutOptions lockout)
    {
        var max = lockout.MaxFailedAccessAttempts;
        var lockedUntil = DateTimeOffset.UtcNow + lockout.DefaultLockoutTimeSpan;

        using var suppress = new TransactionScope(TransactionScopeOption.Suppress, TransactionScopeAsyncFlowOption.Enabled);
        await using var context = new AppDbContext(options, null, null, null);
        // One statement: tries at the same time all count. Like Identity: on the last try the account is locked and the count starts again.
        await context.Users
                     .Where(u => u.Id == userId && u.LockoutEnabled)
                     .ExecuteUpdateAsync(s => s
                         .SetProperty(u => u.LockoutEnd, u => u.AccessFailedCount + 1 >= max ? lockedUntil : u.LockoutEnd)
                         .SetProperty(u => u.AccessFailedCount, u => u.AccessFailedCount + 1 >= max ? 0 : u.AccessFailedCount + 1)
                         .SetProperty(u => u.ConcurrencyStamp, Guid.NewGuid().ToString()), CancellationToken.None);
    }
}

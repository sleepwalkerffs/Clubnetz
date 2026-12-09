using Bookennis.Api.Data;
using Bookennis.Api.Infrastructure.User;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;

namespace Bookennis.Api.Infrastructure.Identity;

/// <summary>
/// Ends the session of a user a platform administrator blocked (<see cref="Domain.User.User.BlockedAt"/>) on their next request. The
/// security stamp check alone would take up to 30 minutes. Whether a user is blocked is cached for <see cref="CacheDuration"/>;
/// <see cref="Forget"/> clears it on this instance when the block changes.
/// </summary>
public static class BlockedUsers
{
    public static readonly TimeSpan CacheDuration = TimeSpan.FromSeconds(30);

    private static string Key(int userId) => $"blocked-user:{userId}";

    public static async Task<bool> IsBlocked(IMemoryCache cache, AppDbContext context, int userId, CancellationToken cancellationToken)
    {
        if (cache.TryGetValue(Key(userId), out bool blocked))
            return blocked;

        blocked = await context.Users.AsNoTracking().AnyAsync(u => u.Id == userId && u.BlockedAt != null, cancellationToken);
        cache.Set(Key(userId), blocked, CacheDuration);
        return blocked;
    }

    public static void Forget(IMemoryCache cache, int userId) => cache.Remove(Key(userId));

    /// <summary>Cookie event, chained before the security stamp check: a blocked user is signed out.</summary>
    public static async Task RejectWhenBlocked(CookieValidatePrincipalContext context)
    {
        if (context.Principal is null || !context.Principal.TryGetId(out var userId))
            return;

        var services = context.HttpContext.RequestServices;
        if (!await IsBlocked(services.GetRequiredService<IMemoryCache>(), services.GetRequiredService<AppDbContext>(), userId, context.HttpContext.RequestAborted))
            return;

        context.RejectPrincipal();
        await context.HttpContext.SignOutAsync(context.Scheme.Name);
    }
}

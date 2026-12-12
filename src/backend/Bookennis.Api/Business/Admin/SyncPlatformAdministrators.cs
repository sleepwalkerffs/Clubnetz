using Bookennis.Api.Config;
using Bookennis.Api.Data;
using Bookennis.Api.Infrastructure.Audit;
using Bookennis.Domain.User;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace Bookennis.Api.Business.Admin;

/// <summary>
/// Gives the role Administrator to exactly the accounts of <paramref name="Emails"/> (the setting
/// <see cref="PlatformSettings.AdministratorEmails"/>) and takes it from every other account. There is no other way to make a platform
/// administrator: whoever takes over an administrator's session can't make more. An empty list changes nothing, so a missing setting
/// never locks the operators out. A listed email without an account is skipped until the account exists.
/// </summary>
[SecurityAudit]
public record SyncPlatformAdministrators(string? Emails) : ICommand<SyncPlatformAdministrators.Result>
{
    public record Result(IReadOnlyList<int> Added, IReadOnlyList<int> Removed, IReadOnlyList<string> WithoutAccount);

    public static IReadOnlyList<string> Parse(string? emails)
        => (emails ?? "").Split([';', ',', ' ', '\n', '\r', '\t'], StringSplitOptions.RemoveEmptyEntries)
            .Select(e => e.Trim().ToUpperInvariant())
            .Distinct()
            .ToList();

    /// <summary>
    /// The same address, only the case of the letters A-Z may differ. Upper-casing a whole address is not enough: "ſupport@…" (long s)
    /// becomes "SUPPORT@…" too, and whoever owns such a look-alike address must not become an administrator.
    /// </summary>
    public static bool SameAddress(string email, string listed)
    {
        if (email.Length != listed.Length)
            return false;
        for (var i = 0; i < email.Length; i++)
        {
            if (email[i] == listed[i])
                continue;
            if (!char.IsAsciiLetter(email[i]) || !char.IsAsciiLetter(listed[i]) || (email[i] | 0x20) != (listed[i] | 0x20))
                return false;
        }

        return true;
    }

    public class Handler(AppDbContext context, ILogger<SyncPlatformAdministrators> logger) : IRequestHandler<SyncPlatformAdministrators, Result>
    {
        private const int Administrator = (int)UserRoles.Administrator;

        public async Task<Result> Handle(SyncPlatformAdministrators request, CancellationToken cancellationToken)
        {
            var wanted = Parse(request.Emails);
            if (wanted.Count == 0)
            {
                logger.LogWarning("Platform__AdministratorEmails is not set: the platform administrators stay as they are");
                return new Result([], [], []);
            }

            // By the email itself, compared in memory (accounts made outside Identity, e.g. seeds, lack the normalized email; children have
            // no email). Only id and email are read, the accounts that match are loaded afterwards.
            // Only confirmed addresses: whoever registers a listed address that has no account yet must not become an administrator by it
            var emails = await context.Users.Where(u => u.Email != null && u.EmailConfirmed).Select(u => new { u.Id, u.Email }).ToListAsync(cancellationToken);
            var listedIds = emails.Where(u => wanted.Any(e => SameAddress(u.Email!, e))).Select(u => u.Id).ToList();
            var listed = await context.Users.Where(u => listedIds.Contains(u.Id)).ToListAsync(cancellationToken);
            if (listed.Count == 0)
            {
                // A typo or accounts that are not confirmed yet must not remove every administrator
                logger.LogWarning("None of Platform__AdministratorEmails has a confirmed account: the platform administrators stay as they are");
                return new Result([], [], wanted);
            }
            var current = await context.UserRoles.Where(r => r.RoleId == Administrator).ToListAsync(cancellationToken);

            var added = new List<int>();
            foreach (var user in listed.Where(u => current.All(r => r.UserId != u.Id)))
            {
                context.UserRoles.Add(new IdentityUserRole<int> { UserId = user.Id, RoleId = Administrator });
                // The role is in the cookie: a new stamp makes the sessions pick it up
                user.SecurityStamp = Guid.NewGuid().ToString("N").ToUpperInvariant();
                added.Add(user.Id);
            }

            var removed = new List<int>();
            foreach (var role in current.Where(r => listed.All(u => u.Id != r.UserId)))
            {
                context.UserRoles.Remove(role);
                removed.Add(role.UserId);
            }

            // Ends the sessions that still carry the role
            if (removed.Count > 0)
                foreach (var user in await context.Users.Where(u => removed.Contains(u.Id)).ToListAsync(cancellationToken))
                    user.SecurityStamp = Guid.NewGuid().ToString("N").ToUpperInvariant();

            await context.SaveChangesAsync(cancellationToken);

            var withoutAccount = wanted.Where(e => listed.All(u => !SameAddress(u.Email!, e))).ToList();
            foreach (var email in withoutAccount)
                logger.LogWarning("Platform administrator {Email} has no account yet", email);
            if (added.Count > 0 || removed.Count > 0)
                logger.LogInformation("Platform administrators: added {Added}, removed {Removed}", added, removed);

            return new Result(added, removed, withoutAccount);
        }
    }
}

/// <summary>Runs <see cref="SyncPlatformAdministrators"/> with the setting: once after every start and every hour.</summary>
public class PlatformAdministratorsJob(IMediator mediator, AppSettings appSettings)
{
    public const string JobId = "platform-administrators";
    public const string Schedule = "17 * * * *";

    public Task Run() => mediator.Send(new SyncPlatformAdministrators(appSettings.Platform.AdministratorEmails));
}

using Bookennis.Api.Config;
using Bookennis.Api.Data;
using Bookennis.Domain.User;
using Microsoft.EntityFrameworkCore;

namespace Bookennis.Api.Business.Support;

/// <summary>Who gets a message to the platform: someone at the support mailbox or a platform administrator.</summary>
public sealed record SupportRecipient(string Email, string Name, string FirstName, Language Language);

public static class SupportRecipients
{
    /// <summary>
    /// The support mailbox of the platform (<c>Platform__SupportEmail</c>, in German); an installation without one sends to its platform
    /// administrators (the role is synced from <c>Platform__AdministratorEmails</c>), each address once.
    /// </summary>
    public static async Task<List<SupportRecipient>> Get(AppDbContext context, AppSettings appSettings, CancellationToken cancellationToken)
    {
        var supportEmail = string.IsNullOrWhiteSpace(appSettings.Platform.SupportEmail) ? null : appSettings.Platform.SupportEmail.Trim();
        if (supportEmail is not null)
            return [new SupportRecipient(supportEmail, "Clubnetz Support", "Team", Language.German)];

        var administrators = await (
            from role in context.UserRoles
            join admin in context.Users on role.UserId equals admin.Id
            where role.RoleId == (int)UserRoles.Administrator && admin.Email != null
            orderby admin.Id
            select new SupportRecipient(admin.Email!, (admin.FirstName + " " + admin.LastName).Trim(), admin.FirstName, admin.Language)
        ).ToListAsync(cancellationToken);
        return administrators.DistinctBy(a => a.Email.Trim().ToLowerInvariant()).ToList();
    }
}

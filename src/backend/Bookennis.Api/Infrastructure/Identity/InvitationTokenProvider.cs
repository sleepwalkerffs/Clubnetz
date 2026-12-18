using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Options;

namespace Bookennis.Api.Infrastructure.Identity;

/// <summary>
/// The token of the link in a club's invitation (<see cref="Business.Account.AcceptInvitation"/>): like the password reset token, but valid
/// for <see cref="Lifespan"/> instead of a day, because members read club emails late. It is bound to the security stamp, so it stops
/// working when the password is set (or reset).
/// </summary>
public class InvitationTokenProvider(IDataProtectionProvider dataProtectionProvider, IOptions<InvitationTokenProviderOptions> options, ILogger<DataProtectorTokenProvider<Domain.User.User>> logger)
    : DataProtectorTokenProvider<Domain.User.User>(dataProtectionProvider, options, logger)
{
    public const string ProviderName = "Invitation";
    public const string Purpose = "AcceptInvitation";
    public static readonly TimeSpan Lifespan = TimeSpan.FromDays(14);
}

public class InvitationTokenProviderOptions : DataProtectionTokenProviderOptions
{
    public InvitationTokenProviderOptions()
    {
        Name = InvitationTokenProvider.ProviderName;
        TokenLifespan = InvitationTokenProvider.Lifespan;
    }
}

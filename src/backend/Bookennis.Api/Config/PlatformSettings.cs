namespace Bookennis.Api.Config;

/// <summary>The operators of the installation.</summary>
public class PlatformSettings
{
    /// <summary>
    /// The email addresses of the platform administrators, separated by ";" or ",", e.g. <c>Platform__AdministratorEmails</c>. The app gives
    /// the role Administrator to exactly these accounts (<see cref="Business.Admin.SyncPlatformAdministrators"/>); nobody can make an
    /// administrator in the app. Not set or empty = the administrators stay as they are (a missing setting never locks everybody out).
    /// </summary>
    public string? AdministratorEmails { get; set; }

    /// <summary>
    /// The support mailbox of the platform (<c>Platform__SupportEmail</c>): it gets the news of a club that registered itself and the replies
    /// to the welcome email. Not set = the platform administrators get the news instead.
    /// </summary>
    public string? SupportEmail { get; set; }
}

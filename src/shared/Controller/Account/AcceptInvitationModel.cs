namespace Bookennis.Shared.Controller.Account;

/// <summary>A member the club imported sets the first password with the link of the club's invitation.</summary>
public record AcceptInvitationModel(string Email, string Token, string NewPassword, bool AcceptPrivacyPolicy)
{
    public string Email { get; init; } = Email.Trim();
}

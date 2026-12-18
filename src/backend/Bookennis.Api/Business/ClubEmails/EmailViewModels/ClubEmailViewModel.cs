using Fusonic.Extensions.Email;

namespace Bookennis.Api.Business.ClubEmails.EmailViewModels;

/// <summary>
/// Generic layout for all club emails. <see cref="BodyHtml"/> is rendered and sanitized by <see cref="ClubEmailRenderer"/>.
/// <see cref="Emoji"/> is shown in the header (the emoji of the email type, like in the template list of the app).
/// </summary>
[EmailView("Emails/ClubEmail")]
public record ClubEmailViewModel(string Title, string BodyHtml, string ClubName, string Emoji, ClubEmailButton? Button = null);

/// <summary>
/// A button of the platform below the club's text, outside the template: for links that carry a secret (a token), which the club's
/// template must never see.
/// </summary>
public record ClubEmailButton(string Text, string Url);

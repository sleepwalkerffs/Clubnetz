namespace Bookennis.Api.Business.ClubEmails;

// The variables that club admins can use in their email templates. Every public property is exposed
// to the Liquid template in snake_case (e.g. Member.FirstName -> {{ member.first_name }}).
// Only put values here that the recipient of the email is allowed to see - never whole entities.

public record MemberVariables(string FirstName, string LastName)
{
    public string FullName => $"{FirstName} {LastName}".Trim();
}

public record ClubVariables(string Name, string? WebsiteUrl, string? ReplyToEmail);

public record SeasonVariables(string From, string To)
{
    public string Period => $"{From} - {To}";
}

public record BadgeVariables(string Name, string Description, string? ImageUrl, bool IsOneTime);

public record BookingVariables(string Date, string Court, string DeletedBy, string Reason);

/// <summary>A booking the member plays in. <c>Date</c> describes the repetition for a recurring booking.</summary>
public record BookingDetailsVariables(string Date, string Time, string Court, string PlayMode, string Players, string Url);

/// <summary>A club event. <c>Time</c> is empty for all-day events.</summary>
public record EventVariables(string Title, string Date, string? Time, string? Location, string? RegistrationDeadline, string Url);

/// <summary>
/// Markdown that is inserted into the email body as it is, e.g. the text of an announcement.
/// Plain strings are escaped instead, so only use this for text written by someone who may format the email.
/// </summary>
public readonly record struct MarkdownText(string Value)
{
    public override string ToString() => Value;
}

public record AnnouncementVariables(string Title, MarkdownText Body, string Url);

/// <summary>
/// A membership order. <c>Amount</c> is formatted with the currency, <c>Members</c> are the names of the covered members,
/// <c>PaymentMethod</c> is empty as long as nothing was paid. <c>Url</c> leads to the page where the recipient acts on it.
/// </summary>
public record MembershipVariables(string Plan, string Season, string Amount, string Members, string PaymentMethod, string Url);

/// <summary>
/// Court time a member bought. <c>Date</c>/<c>Time</c> in the time zone of the club's court sales, <c>Price</c> the full price,
/// <c>Paid</c> how it was paid ("€28.00 online", "1 credit", "1 credit + €8.00 online", "free"). <c>Url</c> leads to the booking page.
/// </summary>
public record CourtPurchaseVariables(string Court, string Date, string Time, string Price, string Paid, string Url);

/// <summary>
/// A clubhouse tab paid in the app. <c>Amount</c> what was paid, <c>Date</c> when (club time zone), <c>Items</c> what was on it
/// ("2× Beer, 1× Schnitzel"), <c>TransactionCode</c> the code of the payment at SumUp. <c>Url</c> leads to My Club (to the clubhouse
/// for the host).
/// </summary>
public record ClubhouseTabVariables(string Amount, string Date, string Items, string TransactionCode, string Url);

public abstract record ClubEmailVariables(MemberVariables Member)
{
    /// <summary>Filled in by <see cref="SendClubEmail"/> from the club the email is sent for.</summary>
    public ClubVariables Club { get; init; } = new(string.Empty, null, null);
}

public record WelcomeEmailVariables(MemberVariables Member, SeasonVariables Season) : ClubEmailVariables(Member);

public record SeasonActivatedEmailVariables(MemberVariables Member, SeasonVariables Season) : ClubEmailVariables(Member);

public record BadgeAwardedEmailVariables(MemberVariables Member, BadgeVariables Badge, string TrophyCaseUrl) : ClubEmailVariables(Member);

public record BookingDeletedEmailVariables(MemberVariables Member, BookingVariables Booking) : ClubEmailVariables(Member);

public record AnnouncementEmailVariables(MemberVariables Member, AnnouncementVariables Announcement) : ClubEmailVariables(Member);

public record BookingAddedEmailVariables(MemberVariables Member, BookingDetailsVariables Booking, string BookedBy) : ClubEmailVariables(Member);

public record BookingReminderEmailVariables(MemberVariables Member, BookingDetailsVariables Booking) : ClubEmailVariables(Member);

/// <summary>Used by all emails about a club event (published, reminder, registration deadline).</summary>
public record ClubEventEmailVariables(MemberVariables Member, EventVariables Event) : ClubEmailVariables(Member);

/// <summary>Used by the emails to the payer of a membership order (payment received, plan confirmed, payment failed).</summary>
public record MembershipEmailVariables(MemberVariables Member, MembershipVariables Membership) : ClubEmailVariables(Member);

/// <summary>To the treasurers: <c>Reason</c> says what happened to the order, <c>Payer</c> who it belongs to.</summary>
public record MembershipNeedsAttentionEmailVariables(MemberVariables Member, MembershipVariables Membership, string Reason, string Payer) : ClubEmailVariables(Member);

/// <summary>To the buyer: the slot is booked (and paid, or its debit started), or the debit failed and the booking was removed.</summary>
public record CourtPurchaseEmailVariables(MemberVariables Member, CourtPurchaseVariables Purchase) : ClubEmailVariables(Member);

/// <summary>To the treasurers: <c>Reason</c> says what happened, <c>Buyer</c> who bought the slot.</summary>
public record CourtPurchaseNeedsAttentionEmailVariables(MemberVariables Member, CourtPurchaseVariables Purchase, string Reason, string Buyer) : ClubEmailVariables(Member);

/// <summary>To the buyer: the club needed the court. <c>Reason</c> says why, <c>Credits</c> what they got back (e.g. "2 booking credits").</summary>
/// <summary>To the member who paid a clubhouse tab in the app.</summary>
public record ClubhouseTabPaidEmailVariables(MemberVariables Member, ClubhouseTabVariables Tab) : ClubEmailVariables(Member);

/// <summary>To the clubhouse host: <c>Reason</c> says what happened to the payment, <c>Guest</c> whose tab it is.</summary>
public record ClubhouseTabNeedsAttentionEmailVariables(MemberVariables Member, ClubhouseTabVariables Tab, string Reason, string Guest) : ClubEmailVariables(Member);

public record CourtPurchaseCompensatedEmailVariables(MemberVariables Member, CourtPurchaseVariables Purchase, string Reason, string Credits) : ClubEmailVariables(Member);

/// <summary>
/// An invoice of the club. <c>Amount</c> and the dates are formatted in the language of the email and the formats of the club. The account to
/// pay to is the <c>Iban</c>, or (US clubs) <c>AccountNumber</c> with <c>RoutingNumber</c>; <c>QrCode</c>: the PDF has a payment QR code (euros and IBAN).
/// </summary>
public record InvoiceVariables(string Number, string Amount, string Date, string DueDate, string? Subject, string? Iban, int Reminders,
    string? AccountNumber = null, string? RoutingNumber = null, bool QrCode = true);

/// <summary>To the recipient of an invoice (a member or somebody outside the club: <c>Member</c> carries the name as written on the invoice), with the PDF.</summary>
public record InvoiceEmailVariables(MemberVariables Member, InvoiceVariables Invoice) : ClubEmailVariables(Member);

/// <summary>A member the club imported: <paramref name="Email"/> is the login. The link to set the password comes as a button of the platform.</summary>
/// <remarks>
/// The link to set the password is no variable: it carries a token, and the club edits the template (an image or a link of its own
/// could send the token anywhere). <see cref="Members.Import.SendMemberInvitationBatch"/> passes it as <see cref="SendClubEmail.Button"/>,
/// which the layout shows below the text.
/// </remarks>
public record MemberInvitationEmailVariables(MemberVariables Member, string Email) : ClubEmailVariables(Member);

/// <summary>A person of a member import who has an account already: <paramref name="JoinUrl"/> lets them join the club after signing in.</summary>
public record ClubJoinInvitationEmailVariables(MemberVariables Member, string Email, string JoinUrl) : ClubEmailVariables(Member);

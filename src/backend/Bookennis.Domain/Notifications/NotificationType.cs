namespace Bookennis.Domain.Notifications;

/// <summary>
/// What a user is notified about. For every type the user chooses the channels (push, email) in the profile.
/// Keep in sync with <c>Bookennis.Shared.Controller.Notifications.NotificationType</c>.
/// </summary>
public enum NotificationType
{
    BookingAdded = 0,
    BookingDeleted = 1,
    BookingReminder = 2,
    ClubEventCreated = 3,
    ClubEventReminder = 4,
    ClubEventRegistrationDeadline = 5,
    ClubAnnouncement = 6,
    BadgeAwarded = 7,

    /// <summary>Somebody looks for players (push only, there is no email for it).</summary>
    PlayRequest = 8,

    /// <summary>The captain booked practice for a team of the member (push only).</summary>
    TeamPractice = 9,

    /// <summary>A match of a team of the member was planned, changed, cancelled or its lineup published; a reminder to say whether they can play (push only).</summary>
    TeamMatch = 10,

    /// <summary>A member sent a receipt (to the treasurer), or the treasurer decided about it (to the member). Push only.</summary>
    ExpenseClaim = 11,

    /// <summary>
    /// What is new in Clubnetz, once per release (see What's new): the email only goes to the people who run a club, the push to them or to
    /// every member, as the operator chooses when publishing.
    /// </summary>
    ProductUpdate = 12,
}

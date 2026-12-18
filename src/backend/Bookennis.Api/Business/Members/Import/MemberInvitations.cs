using Bookennis.Api.Data;
using Bookennis.Domain.Members;
using Bookennis.Domain.Members.Import;

namespace Bookennis.Api.Business.Members.Import;

public static class MemberInvitations
{
    /// <summary>People are invited again at the earliest after this time, so a club can't flood their inboxes.</summary>
    public static readonly TimeSpan ResendAfter = TimeSpan.FromHours(24);

    /// <summary>The invitation and two reminders at most: who doesn't react by then is not emailed again (they can still use "Forgot password").</summary>
    public const int MaxInvitations = 3;

    public const int BatchSize = 50;

    /// <summary>
    /// The members the club imported who can't sign in yet: an own account with an email but without a password. Only imported members
    /// (<see cref="ClubMember.Imported"/>): other members without a password were added some other way and are not the import's business.
    /// Children (accounts that belong to a parent) have no login and are never invited; blocked users neither.
    /// </summary>
    public static IQueryable<ClubMember> WithoutLogin(AppDbContext context, int clubId)
        => from member in context.ClubMembers
           join user in context.Users on member.UserId equals user.Id
           where member.ClubId == clubId && member.Imported && user.Email != null && user.PasswordHash == null && user.BelongsToUserId == null && user.BlockedAt == null
           select member;

    /// <summary>
    /// The open invitations to join the club (people of an import who have an account), without those who joined. <paramref name="sendable"/>
    /// leaves out blocked users too; the counts shown to the club keep them, so the numbers don't tell the club anything about an account.
    /// </summary>
    public static IQueryable<ClubJoinInvitation> OpenJoinInvitations(AppDbContext context, int clubId, bool sendable = true)
        => from invitation in context.ClubJoinInvitations
           join user in context.Users on invitation.UserId equals user.Id
           where invitation.ClubId == clubId && user.Email != null && (!sendable || user.BlockedAt == null)
                 && !context.ClubMembers.Any(m => m.ClubId == clubId && m.UserId == invitation.UserId)
           select invitation;

    /// <summary>Whether someone invited before may get a reminder now: the last email at least <see cref="ResendAfter"/> ago, not yet <see cref="MaxInvitations"/>.</summary>
    public static bool ReminderDue(DateTimeOffset? invitedAt, int count, DateTimeOffset now)
        => invitedAt is { } at && at <= now - ResendAfter && count < MaxInvitations;
}

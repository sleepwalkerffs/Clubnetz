using Bookennis.Domain.Base;

namespace Bookennis.Domain.Members.Import;

/// <summary>
/// A person of a member import who has a Clubnetz account already: the club does not add them (that would show the club the data
/// of the account without the person's consent), it invites them to join. They become a member when they join the club themselves;
/// then the invitation is removed. Gone with the club and with the account.
/// </summary>
public class ClubJoinInvitation : TenantDomainEntity
{
    private ClubJoinInvitation() { }

    public ClubJoinInvitation(int clubId, int userId)
    {
        ClubId = clubId;
        UserId = userId;
    }

    public int UserId { get; private set; }

    /// <summary>When the club last sent the invitation; <c>null</c> = not sent yet.</summary>
    public DateTimeOffset? InvitedAt { get; private set; }

    /// <summary>How often the club invited the person (member import); see <c>MemberInvitations.MaxInvitations</c>.</summary>
    public int InvitationCount { get; private set; }

    public void MarkInvited(DateTimeOffset now)
    {
        InvitedAt = now;
        InvitationCount++;
    }
}

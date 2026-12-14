using System.Runtime.InteropServices;

namespace Bookennis.Domain.Members;

[Guid("532C08C1-EC1D-4287-B944-4939F26042F6")]
public class ClubMember(int userId, int clubId, MemberRole[] userRoles)
    : Member(userId, clubId, userRoles, MemberType.ClubMember)
{
    public override bool CanParticipate => false;

    /// <summary>
    /// When the club last invited the member to set a password (members imported by the club have an account without one).
    /// <c>null</c> = never invited.
    /// </summary>
    public DateTimeOffset? InvitedAt { get; private set; }

    /// <summary>How often the club invited the person (member import); see <c>MemberInvitations.MaxInvitations</c>.</summary>
    public int InvitationCount { get; private set; }

    public void MarkInvited(DateTimeOffset now)
    {
        InvitedAt = now;
        InvitationCount++;
    }
}
using Bookennis.Domain.Billing;

namespace Bookennis.Domain.Members;

/// <summary>
/// Giving roles is the basis (a club must be able to name a second admin without any module). A role that only makes sense with a
/// module can only be given while the club has one of its modules; a member who has it already keeps it when the module ends.
/// </summary>
public static class MemberRoleModules
{
    /// <summary>The modules of which the club needs at least one to give the role; empty = the basis.</summary>
    public static IReadOnlyList<ClubModule> NeededFor(MemberRole role) => role switch
    {
        MemberRole.ClubhouseHost => [ClubModule.Clubhouse],
        MemberRole.Auditor => [ClubModule.Accounting],
        MemberRole.Treasurer => [ClubModule.MemberManagement, ClubModule.OnlinePayments, ClubModule.Accounting],
        _ => [],
    };

    public static bool CanBeGiven(MemberRole role, IReadOnlyCollection<ClubModule> activeModules)
    {
        var needed = NeededFor(role);
        return needed.Count == 0 || needed.Any(activeModules.Contains);
    }
}

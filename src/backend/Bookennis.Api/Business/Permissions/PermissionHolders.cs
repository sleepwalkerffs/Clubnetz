using Bookennis.Api.Data;
using Bookennis.Domain.Members;
using Bookennis.Domain.Permissions;
using Microsoft.EntityFrameworkCore;

namespace Bookennis.Api.Business.Permissions;

/// <summary>Who has a permission in a club, e.g. to tell all treasurers something. Follows <see cref="PermissionEvaluator"/>: it decides for each.</summary>
public static class PermissionHolders
{
    /// <summary>
    /// The members with the permission. Candidates are the members with a role that has it, or with a grant for it; admins are candidates too.
    /// </summary>
    public static async Task<List<int>> MemberIds(AppDbContext context, int clubId, Permission permission, CancellationToken cancellationToken)
    {
        var roles = (await PermissionEvaluator.GetRoleMatrix(context, clubId, cancellationToken))
            .Where(r => r.Value.Contains(permission)).Select(r => r.Key)
            .Append(MemberRole.Admin)
            .Distinct().ToArray();
        var granted = await context.PermissionGrants.IgnoreQueryFilters()
            .Where(g => g.ClubId == clubId && g.Permission == permission && g.Effect == PermissionEffect.Allow)
            .Select(g => g.MemberId).ToListAsync(cancellationToken);
        var candidates = await context.ClubMembers.IgnoreQueryFilters()
            .Where(m => m.ClubId == clubId && (m.UserRoles.Any(r => roles.Contains(r)) || granted.Contains(m.Id)))
            .Select(m => new { m.Id, m.UserRoles })
            .ToListAsync(cancellationToken);

        var result = new List<int>();
        foreach (var member in candidates)
        {
            if (await PermissionEvaluator.Has(context, clubId, member.Id, member.UserRoles, permission, null, null, cancellationToken))
                result.Add(member.Id);
        }
        return result;
    }
}

using Bookennis.Api.Business.Billing;
using Bookennis.Api.Data;
using Bookennis.Domain.Billing;
using Bookennis.Domain.Members;
using Bookennis.Domain.Permissions;
using Microsoft.EntityFrameworkCore;

namespace Bookennis.Api.Business.Permissions;

/// <summary>
/// The one place that decides whether a member has a permission. Order: Admin always has everything; an explicit deny wins;
/// a grant for the resource or a general grant allows; otherwise the role matrix of the club decides.
/// The matrix is read on every call (two small indexed queries), so a change takes effect at once on every server.
/// Grants and a changed matrix are the module Member management: without it the default matrix decides (they are kept and count again
/// once the module is back).
/// </summary>
public static class PermissionEvaluator
{
    /// <summary>
    /// The matrix of the club: what each role may do. A club that never changed it has no rows and gets the defaults.
    /// </summary>
    public static async Task<Dictionary<MemberRole, HashSet<Permission>>> GetRoleMatrix(AppDbContext context, int clubId, CancellationToken cancellationToken)
    {
        var isCustom = await context.Clubs.IgnoreQueryFilters().Where(c => c.Id == clubId).Select(c => c.HasCustomPermissions).SingleOrDefaultAsync(cancellationToken)
                       && await HasMemberManagement(context, clubId, cancellationToken);

        // Rows only count once the admin changed something: a matrix emptied on purpose stays empty
        var rows = isCustom
            ? await context.RolePermissions.IgnoreQueryFilters().Where(r => r.ClubId == clubId).Select(r => new { r.Role, r.Permission }).ToListAsync(cancellationToken)
            : [];

        var cells = isCustom
            ? rows.Where(r => r.Permission != Bookennis.Api.Data.EntityConfigurations.PermissionTextConverter.Unknown).Select(r => (r.Role, r.Permission))
            : PermissionCatalog.DefaultMatrix().Select(c => (c.Role, c.Permission));

        return cells.GroupBy(c => c.Role).ToDictionary(g => g.Key, g => g.Select(c => c.Permission).ToHashSet());
    }

    /// <summary>Custom permissions (grants, a changed matrix) count only with the module Member management.</summary>
    private static async Task<bool> HasMemberManagement(AppDbContext context, int clubId, CancellationToken cancellationToken)
        => (await context.GetActiveClubModules(clubId, cancellationToken)).Contains(ClubModule.MemberManagement);

    /// <summary>The grants of the member as <paramref name="select"/> makes them, none without the module Member management.</summary>
    private static async Task<List<T>> Grants<T>(AppDbContext context, int clubId, int memberId, Permission? permission,
        System.Linq.Expressions.Expression<Func<PermissionGrant, T>> select, CancellationToken cancellationToken)
    {
        if (!await HasMemberManagement(context, clubId, cancellationToken))
            return [];

        return await context.PermissionGrants
            .IgnoreQueryFilters()
            .Where(g => g.ClubId == clubId && g.MemberId == memberId && (permission == null || g.Permission == permission))
            .Select(select)
            .ToListAsync(cancellationToken);
    }

    /// <summary>
    /// Whether the member has the permission. Without a resource it answers "may the member do this at all": a grant limited to one resource
    /// lets the member through the door (<see cref="PermissionInfo.ResourceType"/> must exist), the code that touches the resource checks it again.
    /// </summary>
    public static async Task<bool> Has(
        AppDbContext context, int clubId, int memberId, IReadOnlyCollection<MemberRole> roles, Permission permission,
        PermissionResourceType? resourceType, int? resourceId, CancellationToken cancellationToken)
    {
        if (roles.Contains(MemberRole.Admin))
            return true;

        var grants = await Grants(context, clubId, memberId, permission, g => new { g.ResourceType, g.ResourceId, g.Effect }, cancellationToken);

        bool Applies(PermissionResourceType? type, int? id) => type is null || (resourceType == type && resourceId == id);

        var applicable = grants.Where(g => Applies(g.ResourceType, g.ResourceId)).ToList();
        if (applicable.Any(g => g.Effect == PermissionEffect.Deny))
            return false;

        if (applicable.Any(g => g.Effect == PermissionEffect.Allow))
            return true;

        // At the door a grant for one resource is enough
        if (resourceType is null && grants.Any(g => g.Effect == PermissionEffect.Allow && g.ResourceType is not null))
            return true;

        var matrix = await GetRoleMatrix(context, clubId, cancellationToken);
        return roles.Any(role => matrix.TryGetValue(role, out var permissions) && permissions.Contains(permission));
    }

    /// <summary>The permissions a member has without looking at a resource (for the app to show or hide things; the server decides).</summary>
    public static async Task<List<Permission>> GetEffective(AppDbContext context, int clubId, int memberId, IReadOnlyCollection<MemberRole> roles, CancellationToken cancellationToken)
    {
        if (roles.Contains(MemberRole.Admin))
            return PermissionCatalog.All.Select(p => p.Permission).ToList();

        var grants = await Grants(context, clubId, memberId, null, g => new { g.Permission, g.ResourceType, g.Effect }, cancellationToken);
        var matrix = await GetRoleMatrix(context, clubId, cancellationToken);

        var result = new List<Permission>();
        foreach (var info in PermissionCatalog.All)
        {
            var own = grants.Where(g => g.Permission == info.Permission).ToList();
            if (own.Any(g => g.ResourceType is null && g.Effect == PermissionEffect.Deny))
                continue;

            var allowed = own.Any(g => g.Effect == PermissionEffect.Allow)
                       || roles.Any(role => matrix.TryGetValue(role, out var permissions) && permissions.Contains(info.Permission));
            if (allowed)
                result.Add(info.Permission);
        }

        return result;
    }

    /// <summary>
    /// The permissions the member has only for some resources, or not for some: so the app offers only the courts or play modes that
    /// <see cref="Has"/> would allow. Admins have no limits.
    /// </summary>
    public static async Task<List<PermissionScope>> GetScopes(AppDbContext context, int clubId, int memberId, IReadOnlyCollection<MemberRole> roles, CancellationToken cancellationToken)
    {
        if (roles.Contains(MemberRole.Admin))
            return [];

        var grants = await Grants(context, clubId, memberId, null, g => new { g.Permission, g.ResourceType, g.ResourceId, g.Effect }, cancellationToken);
        if (grants.Count == 0)
            return [];

        var matrix = await GetRoleMatrix(context, clubId, cancellationToken);

        var result = new List<PermissionScope>();
        foreach (var info in PermissionCatalog.All.Where(i => i.ResourceType is not null))
        {
            var own = grants.Where(g => g.Permission == info.Permission).ToList();
            if (own.Count == 0 || own.Any(g => g.ResourceType is null && g.Effect == PermissionEffect.Deny))
                continue;

            List<int> IdsWith(PermissionEffect effect) => own
                .Where(g => g.ResourceType == info.ResourceType && g.Effect == effect && g.ResourceId is not null)
                .Select(g => g.ResourceId!.Value).Distinct().Order().ToList();

            var denied = IdsWith(PermissionEffect.Deny);
            var everywhere = own.Any(g => g.ResourceType is null && g.Effect == PermissionEffect.Allow)
                             || roles.Any(role => matrix.TryGetValue(role, out var permissions) && permissions.Contains(info.Permission));
            var allowed = everywhere ? null : IdsWith(PermissionEffect.Allow).Except(denied).ToList();

            if (allowed is not null || denied.Count > 0)
                result.Add(new PermissionScope(info.Permission, info.ResourceType!.Value, allowed, denied));
        }

        return result;
    }
}

/// <summary>A permission that holds only for <paramref name="AllowedIds"/> (null: every resource) and never for <paramref name="DeniedIds"/>.</summary>
public record PermissionScope(Permission Permission, PermissionResourceType ResourceType, List<int>? AllowedIds, List<int> DeniedIds);

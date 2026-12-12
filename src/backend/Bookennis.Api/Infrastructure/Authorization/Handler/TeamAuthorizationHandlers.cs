using Bookennis.Api.Business.Teams;
using Bookennis.Api.Data;
using Bookennis.Api.Infrastructure.Authorization.Models;
using Bookennis.Api.Infrastructure.Authorization.Requirements;
using Bookennis.Api.Infrastructure.Tenant;
using Bookennis.Api.Infrastructure.User;
using Microsoft.AspNetCore.Authorization;

namespace Bookennis.Api.Infrastructure.Authorization.Handler;

/// <summary>Who may open the teams page: <see cref="TeamRights.ManageScope"/> is not <see cref="TeamManageScope.None"/>.</summary>
public class TeamManagerAuthorizationHandler(AppDbContext dbContext, ITenantService tenantService) : AuthorizationHandler<TeamManagerRequirement>
{
    protected override async Task HandleRequirementAsync(AuthorizationHandlerContext context, TeamManagerRequirement requirement)
    {
        if (!context.User.IsAuthenticated() || !tenantService.TryGetTenantId(out var clubId) || !context.User.TryGetId(out var userId))
            return;

        if (await TeamRights.ManageScope(dbContext, clubId, userId, CancellationToken.None) != TeamManageScope.None)
            context.Succeed(requirement);
    }
}

/// <summary>A team of this club that the user may manage; 403 for every other team, whether it exists or not.</summary>
public class ManagesTeamAuthorizationHandler(AppDbContext dbContext, ITenantService tenantService)
    : AuthorizationHandler<ManagesTeamRequirement, TeamAuthorizationModel>
{
    protected override async Task HandleRequirementAsync(AuthorizationHandlerContext context, ManagesTeamRequirement requirement, TeamAuthorizationModel resource)
    {
        if (!context.User.IsAuthenticated() || !tenantService.TryGetTenantId(out var clubId) || !context.User.TryGetId(out var userId))
            return;

        if (await TeamRights.MayManage(dbContext, clubId, userId, resource.TeamId, CancellationToken.None))
            context.Succeed(requirement);
    }
}

/// <summary>The captain of the team or a manager of it.</summary>
public class BooksTeamPracticeAuthorizationHandler(AppDbContext dbContext, ITenantService tenantService)
    : AuthorizationHandler<BooksTeamPracticeRequirement, TeamAuthorizationModel>
{
    protected override async Task HandleRequirementAsync(AuthorizationHandlerContext context, BooksTeamPracticeRequirement requirement, TeamAuthorizationModel resource)
    {
        if (!context.User.IsAuthenticated() || !tenantService.TryGetTenantId(out var clubId) || !context.User.TryGetId(out var userId))
            return;

        if (await TeamRights.MayBookPractice(dbContext, clubId, userId, resource.TeamId, CancellationToken.None))
            context.Succeed(requirement);
    }
}

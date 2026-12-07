using Bookennis.Api.Business.Clubs;
using Bookennis.Api.Data;
using Bookennis.Api.Infrastructure.Tenant;
using Bookennis.Domain.Billing;
using Bookennis.Domain.Exceptions;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.EntityFrameworkCore;

namespace Bookennis.Api.Business.Billing;

/// <summary>
/// The modules a club has today (local day of the club): every module one of its grants covers. The one rule that decides it;
/// the club profile, the module filter and the billing pages use it.
/// </summary>
public record GetActiveClubModules(int ClubId) : IQuery<IReadOnlyList<ClubModule>>
{
    public class Handler(AppDbContext context) : IRequestHandler<GetActiveClubModules, IReadOnlyList<ClubModule>>
    {
        public async Task<IReadOnlyList<ClubModule>> Handle(GetActiveClubModules request, CancellationToken cancellationToken)
            => await context.GetActiveClubModules(request.ClubId, cancellationToken);
    }
}

public static class ClubModuleQueries
{
    public static async Task<List<ClubModule>> GetActiveClubModules(this AppDbContext context, int clubId, CancellationToken cancellationToken)
    {
        var today = (await context.GetClubRegion(clubId, cancellationToken)).Today();
        // Without the tenant filter, so background jobs and the admin panel read the same; the club is filtered here
        var modules = await context.ClubModuleGrants.IgnoreQueryFilters()
            .Where(g => g.ClubId == clubId && g.ValidFrom <= today && (g.ValidUntil == null || g.ValidUntil >= today))
            .Select(g => g.Module)
            .Distinct()
            .ToListAsync(cancellationToken);
        return ClubModules.Normalize(modules);
    }
}

public static class ClubModuleMediatorExtensions
{
    /// <summary>For a part of an endpoint that belongs to a module (the endpoint itself is the basis): 412 like <see cref="RequiresModuleAttribute"/>.</summary>
    public static async Task EnsureClubModule(this IMediator mediator, int clubId, ClubModule module, CancellationToken cancellationToken)
    {
        if (!(await mediator.Send(new GetActiveClubModules(clubId), cancellationToken)).Contains(module))
            throw new PreconditionException(BillingErrorCode.ClubModuleNotIncluded, [module.ToString()], $"The club has not booked the module {module}.");
    }
}

/// <summary>
/// The endpoints of a controller or action belong to a module: a club without it gets 412 <see cref="BillingErrorCode.ClubModuleNotIncluded"/>
/// (with the module as detail), also for application administrators in support mode and for API keys. Several attributes = all modules are needed.
/// </summary>
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Method, AllowMultiple = true)]
public sealed class RequiresModuleAttribute(ClubModule module) : Attribute
{
    public ClubModule Module { get; } = module;
}

/// <summary>
/// Global MVC filter for <see cref="RequiresModuleAttribute"/>. It runs after authorization, so a caller who may not use the endpoint
/// learns nothing about the club's modules. Only club routes are checked (a route without a club has no tenant).
/// </summary>
public class ClubModuleFilter(IMediator mediator, ITenantService tenantService) : IAsyncActionFilter
{
    public async Task OnActionExecutionAsync(ActionExecutingContext context, ActionExecutionDelegate next)
    {
        var required = context.ActionDescriptor.EndpointMetadata.OfType<RequiresModuleAttribute>().Select(a => a.Module).Distinct().ToList();
        if (required.Count > 0 && tenantService.TryGetTenantId(out var clubId))
        {
            var active = await mediator.Send(new GetActiveClubModules(clubId), context.HttpContext.RequestAborted);
            var missing = required.FirstOrDefault(m => !active.Contains(m), (ClubModule)(-1));
            if ((int)missing >= 0)
                throw new PreconditionException(BillingErrorCode.ClubModuleNotIncluded, [missing.ToString()], $"The club has not booked the module {missing}.");
        }

        await next();
    }
}

using Bookennis.Api.Business.Clubs;
using Bookennis.Api.Data;
using Bookennis.Api.Infrastructure.Tenant;
using Bookennis.Api.Infrastructure.User;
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

/// <summary>
/// Whether the club's basis is active today (a club without it is locked) and the modules it has (none without the basis). A club a
/// platform administrator deactivated (<see cref="Admin.SetAdminClubDeactivated"/>) keeps its basis and modules for support mode;
/// <see cref="ClubModuleFilter"/> and the API keys refuse everybody else, and background jobs check <see cref="IsDeactivated"/>.
/// </summary>
public record ClubAccess(bool HasBasis, IReadOnlyList<ClubModule> Modules, bool IsDeactivated = false);

/// <summary>The basis and the modules of a club today, the one rule behind <see cref="ClubModuleFilter"/> and the club profile.</summary>
public record GetClubAccess(int ClubId) : IQuery<ClubAccess>
{
    public class Handler(AppDbContext context) : IRequestHandler<GetClubAccess, ClubAccess>
    {
        public async Task<ClubAccess> Handle(GetClubAccess request, CancellationToken cancellationToken)
            => await context.GetClubAccess(request.ClubId, cancellationToken);
    }
}

public static class ClubModuleQueries
{
    public static async Task<List<ClubModule>> GetActiveClubModules(this AppDbContext context, int clubId, CancellationToken cancellationToken)
        => [.. (await context.GetClubAccess(clubId, cancellationToken)).Modules];

    public static async Task<ClubAccess> GetClubAccess(this AppDbContext context, int clubId, CancellationToken cancellationToken)
    {
        var today = (await context.GetClubRegion(clubId, cancellationToken)).Today();
        // Without the tenant filter, so background jobs and the admin panel read the same; the club is filtered here
        var granted = await context.ClubModuleGrants.IgnoreQueryFilters()
            .Where(g => g.ClubId == clubId && g.ValidFrom <= today && (g.ValidUntil == null || g.ValidUntil >= today))
            .Select(g => g.Module)
            .Distinct()
            .ToListAsync(cancellationToken);

        // The modules only count while the basis runs
        var hasBasis = granted.Contains(ClubModule.Basis);
        var deactivated = await context.Clubs.IgnoreQueryFilters().AnyAsync(c => c.Id == clubId && c.DeactivatedAt != null, cancellationToken);
        return new ClubAccess(hasBasis, hasBasis ? ClubModules.Normalize(granted) : [], deactivated);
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
/// The endpoint works for a club without an active basis (a locked club): what its admin needs to start paying (billing, the courts it pays
/// for) and what the app needs to show the club as locked (the club profile and details). Everything else answers 412
/// <see cref="BillingErrorCode.ClubBasisNotIncluded"/>.
/// </summary>
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Method)]
public sealed class AllowWithoutBasisAttribute : Attribute;

/// <summary>
/// Global MVC filter for the basis and <see cref="RequiresModuleAttribute"/>. It runs after authorization, so a caller who may not use the
/// endpoint learns nothing about the club's modules. Only club routes are checked (a route without a club has no tenant).
/// A club without an active basis is locked: every endpoint answers 412 <see cref="BillingErrorCode.ClubBasisNotIncluded"/> unless it is
/// marked <see cref="AllowWithoutBasisAttribute"/>; application administrators (support mode) pass. Modules are checked for everybody.
/// A deactivated club answers 412 <see cref="Admin.ClubDeactivationErrorCode.ClubDeactivated"/> to everybody but application
/// administrators, unless the endpoint is marked <see cref="Admin.AllowWhenDeactivatedAttribute"/>.
/// </summary>
public class ClubModuleFilter(IMediator mediator, ITenantService tenantService) : IAsyncActionFilter
{
    public async Task OnActionExecutionAsync(ActionExecutingContext context, ActionExecutionDelegate next)
    {
        if (tenantService.TryGetTenantId(out var clubId))
        {
            var metadata = context.ActionDescriptor.EndpointMetadata;
            var required = metadata.OfType<RequiresModuleAttribute>().Select(a => a.Module).Distinct().ToList();
            var isAdministrator = context.HttpContext.User.IsAdministrator();
            var basisNeeded = !metadata.OfType<AllowWithoutBasisAttribute>().Any() && !isAdministrator;
            var activeNeeded = !metadata.OfType<Admin.AllowWhenDeactivatedAttribute>().Any() && !isAdministrator;
            if (required.Count > 0 || basisNeeded || activeNeeded)
            {
                var access = await mediator.Send(new GetClubAccess(clubId), context.HttpContext.RequestAborted);
                if (activeNeeded && access.IsDeactivated)
                    throw new PreconditionException(Admin.ClubDeactivationErrorCode.ClubDeactivated, "The club is deactivated.");
                if (basisNeeded && !access.HasBasis)
                    throw new PreconditionException(BillingErrorCode.ClubBasisNotIncluded, "The club is not active: its basis is not booked.");

                var missing = required.FirstOrDefault(m => !access.Modules.Contains(m), (ClubModule)(-1));
                if ((int)missing >= 0)
                    throw new PreconditionException(BillingErrorCode.ClubModuleNotIncluded, [missing.ToString()], $"The club has not booked the module {missing}.");
            }
        }

        await next();
    }
}

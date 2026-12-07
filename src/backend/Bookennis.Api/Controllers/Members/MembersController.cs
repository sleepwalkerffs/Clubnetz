using Bookennis.Api.Business.Billing;
using Bookennis.Domain.Billing;
using Bookennis.Api.Business.Members;
using Bookennis.Api.Infrastructure.Authorization;
using Bookennis.Api.Infrastructure.Authorization.Models;
using Bookennis.Api.Infrastructure.Utils.Paging;
using Bookennis.Api.Infrastructure.User;
using Bookennis.Api.Infrastructure.Utils.Sorting;
using Bookennis.Domain.Members;
using Bookennis.Shared.Controller.Members;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Bookennis.Api.Controllers.Members;

[Authorize(AuthorizationPolicies.ApplicationUser)]
public class MembersController(IMediator mediator, IAuthorizationService authorizationService) : ClubControllerBase
{
    [HttpGet]
    [Authorize(AuthorizationPolicies.ClubMemberViewer)]
    public async Task<GetMembersResult> GetMembers([FromRoute] int clubId, [FromQuery] PaginationParameters pagination, [FromQuery] SortParameters? sort, [FromQuery] MemberFilter filter, CancellationToken cancellationToken)
    {
        // Searching by name is the basis; the other filters (who did not come back, roles, age, ...) are the module Member management
        if (filter.UsesMoreThanSearch())
            await mediator.EnsureClubModule(clubId, ClubModule.MemberManagement, cancellationToken);
        return await mediator.Send(new GetMembers(pagination, sort, filter), cancellationToken);
    }

    [RequiresModule(ClubModule.MemberManagement)]
    [HttpGet("emails")]
    [Authorize(AuthorizationPolicies.ClubMemberViewer)]
    public async Task<GetMemberEmailsResult> GetMemberEmails([FromQuery] MemberFilter filter, CancellationToken cancellationToken)
        => await mediator.Send(new GetMemberEmails(filter), cancellationToken);

    [HttpGet("summary")]
    [Authorize(AuthorizationPolicies.ClubMemberViewer)]
    public async Task<GetMembersSummaryResult> GetMembersSummary(CancellationToken cancellationToken)
        => await mediator.Send(new GetMembersSummary(), cancellationToken);

    [RequiresModule(ClubModule.MemberManagement)]
    [HttpGet("{memberId:int}/overview")]
    [Authorize(AuthorizationPolicies.ClubMemberViewer)]
    public async Task<GetMemberOverviewResult> GetMemberOverview([FromRoute] int clubId, int memberId, CancellationToken cancellationToken)
        => await mediator.Send(new GetMemberOverview(clubId, memberId), cancellationToken);

    [HttpGet("{memberId:int}")]
    [Authorize(AuthorizationPolicies.Member)]
    public async Task<MembersDetailResult> GetMember(int memberId, CancellationToken cancellationToken)
    {
        // The full record (email, birthday, roles, ...): members read their own, member viewers the one of everybody
        if (!(await authorizationService.AuthorizeAsync(HttpContext.User, AuthorizationPolicies.ClubMemberViewer)).Succeeded)
            (await authorizationService.AuthorizeAsync(HttpContext.User, new MemberAuthorizationModel(memberId), AuthorizationPolicies.Member)).EnsureSucceeded();

        return await mediator.Send(new GetMember(memberId), cancellationToken);
    }

    /// <summary>Name and picture of a player of the club or of a club it shares its players with. All a member gets to know about somebody else.</summary>
    [HttpGet("{memberId:int}/profile")]
    [Authorize(AuthorizationPolicies.Member)]
    public async Task<MemberProfileResult> GetMemberProfile(int memberId, CancellationToken cancellationToken)
    {
        // Members who are not active (not enrolled, no staff role) only see their own profile
        await authorizationService.EnsureSelfOrActiveMember(HttpContext.User, memberId);
        return await mediator.Send(new GetMemberProfile(memberId), cancellationToken);
    }

    [HttpPatch("{memberId:int}/BookingOptions")]
    [Authorize(AuthorizationPolicies.ClubAdministrator)]
    public async Task EditMember(int memberId, UpdateMemberBookingOptionsRequest editMember, CancellationToken cancellationToken)
        => await mediator.Send(new UpdateMemberBookingOptions(memberId, editMember.AllowedSeasonIds, editMember.BookingsPerWeek,
            editMember.SeasonSports?.GroupBy(s => s.SeasonId).ToDictionary(g => g.Key, g => (g.Last().Sports ?? []).Select(x => (Domain.Courts.Sport)x).ToArray())), cancellationToken);

    // Giving roles is the basis (a second admin, the host of the clubhouse); UpdateMemberRoles checks the roles of a module
    [HttpPatch("{memberId:int}/Roles")]
    [Authorize(AuthorizationPolicies.ClubAdministrator)]
    public async Task UpdateMemberRoles(int memberId, UpdateMemberRolesRequest request, CancellationToken cancellationToken)
        => await mediator.Send(new UpdateMemberRoles(memberId, request.Roles.Select(r => (MemberRole)r).ToArray()), cancellationToken);

    [HttpGet("{memberId:int}/BookingHistory")]
    [Authorize(AuthorizationPolicies.AnyMember)]
    public async Task<GetMemberBookingHistoryResult> GetBookingHistory(int memberId, [FromQuery] int seasonId, CancellationToken cancellationToken)
    {
        // Members read their own history, member viewers the history of everybody (with the module Member management)
        var viewer = (await authorizationService.AuthorizeAsync(HttpContext.User, AuthorizationPolicies.ClubMemberViewer)).Succeeded;
        if (!viewer)
            (await authorizationService.AuthorizeAsync(HttpContext.User, new MemberAuthorizationModel(memberId), AuthorizationPolicies.Member)).EnsureSucceeded();

        return await mediator.Send(new GetMemberBookingHistory(memberId, seasonId, viewer ? HttpContext.User.GetId() : null), cancellationToken);
    }
}
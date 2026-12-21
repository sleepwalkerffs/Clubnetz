using Bookennis.Api.Business.Billing;
using Bookennis.Api.Business.Clubs;
using Bookennis.Api.Business.Members;
using Bookennis.Api.Business.Permissions;
using Bookennis.Domain.Permissions;
using Bookennis.Api.Data;
using Bookennis.Domain.Members;
using Bookennis.Shared.Controller.ClubProfile;
using Microsoft.EntityFrameworkCore;

namespace Bookennis.Api.Business.ClubProfile;

/// <summary>
/// <see cref="SupportClubId"/> is set for application administrators: the club they opened. If they are not a member
/// of it, they get a profile without a member, with the rights of a club admin (support mode).
/// </summary>
public record GetClubProfile(int UserId, int? SupportClubId = null) : IQuery<GetClubProfileResult>
{
    public class Handler(AppDbContext context) : IRequestHandler<GetClubProfile, GetClubProfileResult>
    {
        public async Task<GetClubProfileResult> Handle(GetClubProfile request, CancellationToken cancellationToken)
        {
            // Only the ClubMember: a former guest may still have a GuestMember of historic bookings, which gives no access
            var result = await (from club in context.Clubs
                                join member in context.ClubMembers on club.Id equals member.ClubId
                                where member.UserId == request.UserId && member.MemberType == MemberType.ClubMember
                                orderby member.Id
                                select new GetClubProfileResult
                                {
                                    ClubName = club.Name,
                                    TimeZoneId = club.TimeZoneId,
                                    Country = (Bookennis.Shared.Controller.Shared.Country)club.Country,
                                    Currency = club.Currency,
                                    MainSport = (Bookennis.Shared.Controller.Shared.Sport)club.MainSport,
                                    MemberId = member.Id,
                                    Role = member.UserRoles.Select(x => (Bookennis.Shared.Controller.Shared.MemberRole)x).ToArray(),
                                }).FirstOrDefaultAsync(cancellationToken);

            if (result is not null)
            {
                var clubId = await context.ClubMembers.Where(m => m.Id == result.MemberId).Select(m => m.ClubId).SingleAsync(cancellationToken);
                result.IsActiveMember = await ActiveMembership.IsActive(context, clubId, result.MemberId, cancellationToken)
                                        || request.SupportClubId is not null;
                result.IsInTeam = await Teams.TeamRights.IsInTeamThisSeason(context, clubId, request.UserId, cancellationToken);
                result.HasTeams = await Teams.TeamRights.ClubHasTeamsThisSeason(context, clubId, cancellationToken);

                var roles = result.Role.Select(r => (MemberRole)r).ToArray();
                var effective = await PermissionEvaluator.GetEffective(context, clubId, result.MemberId, roles, cancellationToken);
                result.Permissions = effective.Select(p => (Bookennis.Shared.Controller.Permissions.Permission)p).ToList();
                var scopes = await PermissionEvaluator.GetScopes(context, clubId, result.MemberId, roles, cancellationToken);
                result.PermissionScopes = scopes.Select(s => new Bookennis.Shared.Controller.Permissions.PermissionScopeDto
                {
                    Permission = (Bookennis.Shared.Controller.Permissions.Permission)s.Permission,
                    ResourceType = (Bookennis.Shared.Controller.Permissions.PermissionResourceType)s.ResourceType,
                    AllowedIds = s.AllowedIds,
                    DeniedIds = s.DeniedIds,
                }).ToList();
                var pinnedCards = await context.MemberStartPageSettings.Where(s => s.MemberId == result.MemberId).Select(s => s.PinnedCards).FirstOrDefaultAsync(cancellationToken);
                result.PinnedCards = (pinnedCards ?? []).Select(c => (Bookennis.Shared.Controller.ClubProfile.MyClubCard)c).ToList();
                await SetAccess(result, clubId, cancellationToken);
                return result;
            }

            if (request.SupportClubId is { } supportClubId)
            {
                result = await context.Clubs
                    .Where(club => club.Id == supportClubId)
                    .Select(club => new GetClubProfileResult
                    {
                        ClubName = club.Name,
                        TimeZoneId = club.TimeZoneId,
                        Country = (Bookennis.Shared.Controller.Shared.Country)club.Country,
                        Currency = club.Currency,
                        MainSport = (Bookennis.Shared.Controller.Shared.Sport)club.MainSport,
                        MemberId = 0,
                        Role = new[] { Bookennis.Shared.Controller.Shared.MemberRole.Admin },
                        IsSupportMode = true,
                        IsActiveMember = true,
                        Permissions = PermissionCatalog.All.Select(p => (Bookennis.Shared.Controller.Permissions.Permission)p.Permission).ToList(),
                    }).FirstOrDefaultAsync(cancellationToken);
                if (result is not null)
                    await SetAccess(result, supportClubId, cancellationToken);
            }

            return result ?? throw new Fusonic.Extensions.Common.Entities.EntityNotFoundException();
        }

        /// <summary>The basis (a club without it is locked), the modules of today and the logo.</summary>
        private async Task SetAccess(GetClubProfileResult result, int clubId, CancellationToken cancellationToken)
        {
            var access = await context.GetClubAccess(clubId, cancellationToken);
            result.HasBasis = access.HasBasis;
            result.IsDeactivated = access.IsDeactivated;
            result.Modules = access.Modules.Select(m => (Bookennis.Shared.Controller.Billing.ClubModule)m).ToList();
            result.LogoUrl = await context.GetClubLogoUrl(clubId, cancellationToken);
        }
    }
}

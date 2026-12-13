using Bookennis.Api.Data;
using Bookennis.Domain.Members;
using Fusonic.Extensions.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;

namespace Bookennis.Api.Business.Badges;

public record AwardOneTimeBadge(int ClubId, int OneTimeBadgeId, List<int> MemberIds) : ICommand
{
    public class Handler(AppDbContext context) : IRequestHandler<AwardOneTimeBadge>
    {
        public async Task<Unit> Handle(AwardOneTimeBadge request, CancellationToken cancellationToken)
        {
            await context.OneTimeBadges.SingleRequiredAsync(b => b.Id == request.OneTimeBadgeId && b.ClubId == request.ClubId, cancellationToken);

            // Only club members of this club (awards are not tenant entities: ids of other clubs must not get the badge)
            var clubMemberIds = await context.ClubMembers
                .Where(m => m.ClubId == request.ClubId && request.MemberIds.Contains(m.Id))
                .Select(m => m.Id)
                .ToListAsync(cancellationToken);

            var alreadyAwardedMemberIds = await context.MemberOneTimeBadges
                .Where(motb => motb.OneTimeBadgeId == request.OneTimeBadgeId && clubMemberIds.Contains(motb.MemberId))
                .Select(motb => motb.MemberId)
                .ToListAsync(cancellationToken);

            var newMemberIds = clubMemberIds.Distinct().Except(alreadyAwardedMemberIds);

            foreach (var memberId in newMemberIds)
                context.MemberOneTimeBadges.Add(new MemberOneTimeBadge(memberId, request.OneTimeBadgeId));

            await context.SaveChangesAsync(cancellationToken);

            return default;
        }
    }
}

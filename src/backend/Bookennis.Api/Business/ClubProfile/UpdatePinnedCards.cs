using Bookennis.Api.Data;
using Bookennis.Domain.Members;
using Microsoft.EntityFrameworkCore;

namespace Bookennis.Api.Business.ClubProfile;

/// <summary>Sets the cards the member pinned on "My club", in the order they are shown. Unknown and repeated cards are left out.</summary>
public record UpdatePinnedCards(int ClubId, int UserId, IReadOnlyList<MyClubCard> Cards) : ICommand
{
    public class Handler(AppDbContext context) : IRequestHandler<UpdatePinnedCards>
    {
        public async Task<Unit> Handle(UpdatePinnedCards request, CancellationToken cancellationToken)
        {
            // In support mode there is no member (and no "My club")
            var memberId = await context.ClubMembers
                .Where(m => m.ClubId == request.ClubId && m.UserId == request.UserId)
                .Select(m => (int?)m.Id)
                .FirstOrDefaultAsync(cancellationToken)
                ?? throw new Fusonic.Extensions.Common.Entities.EntityNotFoundException(typeof(ClubMember));

            // Two cards pinned right after each other can both be the first: the second request waits here for the row of the other one
            await context.Database.ExecuteSqlAsync(
                $"""INSERT INTO "MemberStartPageSettings" ("MemberId", "PinnedCards") VALUES ({memberId}, ARRAY[]::integer[]) ON CONFLICT DO NOTHING""", cancellationToken);

            var settings = await context.MemberStartPageSettings.SingleAsync(s => s.MemberId == memberId, cancellationToken);
            settings.PinCards(request.Cards);
            await context.SaveChangesAsync(cancellationToken);
            return default;
        }
    }
}

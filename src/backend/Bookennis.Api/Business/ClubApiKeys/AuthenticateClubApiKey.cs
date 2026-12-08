using Bookennis.Api.Data;
using Bookennis.Domain.Clubs.ApiKeys;
using Microsoft.EntityFrameworkCore;
using Bookennis.Api.Infrastructure.Audit;

namespace Bookennis.Api.Business.ClubApiKeys;

/// <summary>
/// Checks an API key for a request to the club and returns who it acts as, or <c>null</c> when it must be rejected:
/// unknown, expired, a key of another club, its creator is no longer an admin of the club or is blocked, or the club is deactivated.
/// </summary>
[NotAudited]
public record AuthenticateClubApiKey(string Token, int ClubId) : ICommand<AuthenticatedClubApiKey?>
{
    /// <summary>The last use is only written this often, so reading with a key does not write on every request.</summary>
    public static readonly TimeSpan LastUsedPrecision = TimeSpan.FromMinutes(5);

    public class Handler(AppDbContext context) : IRequestHandler<AuthenticateClubApiKey, AuthenticatedClubApiKey?>
    {
        public async Task<AuthenticatedClubApiKey?> Handle(AuthenticateClubApiKey request, CancellationToken cancellationToken)
        {
            if (!ClubApiKey.IsToken(request.Token))
                return null;

            var now = DateTimeOffset.UtcNow;
            var hash = ClubApiKey.Hash(request.Token);

            var key = await context.ClubApiKeys
                .IgnoreQueryFilters()
                .Where(k => k.KeyHash == hash && k.ClubId == request.ClubId)
                .Select(k => new
                {
                    k.Id,
                    k.CreatedByUserId,
                    k.IsReadOnly,
                    k.ExpiresAt,
                    k.LastUsedAt,
                    CreatorIsAdmin = context.ClubAdmins(request.ClubId).Any(m => m.UserId == k.CreatedByUserId),
                    CreatorIsBlocked = context.Users.Any(u => u.Id == k.CreatedByUserId && u.BlockedAt != null),
                    ClubIsDeactivated = context.Clubs.IgnoreQueryFilters().Any(c => c.Id == request.ClubId && c.DeactivatedAt != null),
                    CreatorName = context.Users.Where(u => u.Id == k.CreatedByUserId).Select(u => u.FirstName + " " + u.LastName).FirstOrDefault(),
                })
                .FirstOrDefaultAsync(cancellationToken);

            if (key is null || !key.CreatorIsAdmin || key.CreatorIsBlocked || key.ClubIsDeactivated || (key.ExpiresAt is not null && key.ExpiresAt <= now))
                return null;

            if (key.LastUsedAt is null || now - key.LastUsedAt > LastUsedPrecision)
            {
                await context.ClubApiKeys
                    .IgnoreQueryFilters()
                    .Where(k => k.Id == key.Id)
                    .ExecuteUpdateAsync(k => k.SetProperty(x => x.LastUsedAt, now), cancellationToken);
            }

            return new AuthenticatedClubApiKey(key.Id, request.ClubId, key.CreatedByUserId, key.IsReadOnly, key.CreatorName);
        }
    }
}

/// <summary>Who a request with the key acts as. <c>UserName</c> is the creator's name, so the audit log can name them.</summary>
public record AuthenticatedClubApiKey(int ClubApiKeyId, int ClubId, int UserId, bool IsReadOnly, string? UserName = null);

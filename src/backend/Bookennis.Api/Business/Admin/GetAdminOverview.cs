using Bookennis.Api.Data;
using Bookennis.Shared.Controller.Admin;
using Microsoft.EntityFrameworkCore;

namespace Bookennis.Api.Business.Admin;

/// <summary>The numbers of the whole platform for the start page of the admin panel.</summary>
public record GetAdminOverview : IQuery<AdminOverviewResult>
{
    public const int RecentUserCount = 6;

    public class Handler(AppDbContext context) : IRequestHandler<GetAdminOverview, AdminOverviewResult>
    {
        public async Task<AdminOverviewResult> Handle(GetAdminOverview request, CancellationToken cancellationToken)
        {
            var now = DateTimeOffset.UtcNow;
            var since = now.AddDays(-AdminClubQueryExtensions.ActivityDays);
            var sinceUtc = since.UtcDateTime;

            // Children without a login belong to their parent and are not accounts of their own
            var users = context.Users.Where(u => u.BelongsToUserId == null);

            var recentUsers = await users
                .OrderByDescending(u => u.Metadata.Created)
                .ThenByDescending(u => u.Id)
                .Take(RecentUserCount)
                .Select(u => new AdminRecentUser
                {
                    Id = u.Id,
                    FullName = u.FullName,
                    Email = u.Email,
                    EmailConfirmed = u.EmailConfirmed,
                    RegisteredAt = u.Metadata.Created
                })
                .AsNoTracking()
                .ToListAsync(cancellationToken);

            return new AdminOverviewResult
            {
                ClubCount = await context.Clubs.CountAsync(cancellationToken),
                ClubsWithoutActiveSeason = await context.Clubs.CountAsync(cancellationToken) - (await context.ClubsWithActiveSeason(cancellationToken)).Count,
                UserCount = await users.CountAsync(cancellationToken),
                UnconfirmedUserCount = await users.CountAsync(u => !u.EmailConfirmed, cancellationToken),
                NewUsersLast30Days = await users.CountAsync(u => u.Metadata.Created >= sinceUtc, cancellationToken),
                BookingsLast30Days = await context.Bookings.CountAsync(b => b.Interval.From >= since && b.Interval.From <= now, cancellationToken),
                UpcomingBookings = await context.Bookings.CountAsync(b => b.Interval.From > now, cancellationToken),
                RecentUsers = recentUsers,
                // Release notes nobody sees yet: the dashboard reminds the operator to publish them
                UnpublishedReleases = await context.ProductReleases
                    .Where(r => r.PublishedAt == null && r.Entries.Any(e => e.IsIncluded))
                    .OrderBy(r => r.Id)
                    .Select(r => r.Version)
                    .ToListAsync(cancellationToken),
                PlatformAdministrators = await (from role in context.UserRoles
                                                join user in context.Users on role.UserId equals user.Id
                                                where role.RoleId == (int)Bookennis.Domain.User.UserRoles.Administrator
                                                orderby user.FullName
                                                select new AdminRecentUser
                                                {
                                                    Id = user.Id,
                                                    FullName = user.FullName,
                                                    Email = user.Email,
                                                    EmailConfirmed = user.EmailConfirmed,
                                                    RegisteredAt = user.Metadata.Created
                                                }).AsNoTracking().ToListAsync(cancellationToken)
            };
        }
    }
}

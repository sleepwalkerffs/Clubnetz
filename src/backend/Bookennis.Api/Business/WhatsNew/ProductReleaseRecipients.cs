using Bookennis.Api.Business.Members;
using Bookennis.Api.Data;
using Bookennis.Domain.Members;
using Bookennis.Domain.Notifications;
using Bookennis.Domain.User;
using Microsoft.EntityFrameworkCore;

namespace Bookennis.Api.Business.WhatsNew;

/// <summary>Who gets the email about a release, in their language.</summary>
public sealed record ProductReleaseEmailRecipient(int UserId, string Email, string FirstName, string LastName, Language Language);

/// <summary>
/// Who the platform tells about a release. <b>The email only goes to the people who run a club</b> (<see cref="StaffRoles"/>): the clubs
/// are the customers of the platform, their members hear from their club (the staff turn the news for members into a club news post).
/// Members get the release in the app, and a push notification only when the operator chooses that.
/// </summary>
public static class ProductReleaseRecipients
{
    /// <summary>
    /// The staff roles and the auditor. Not the clubhouse host: a business partner of the club, not somebody who runs it.
    /// </summary>
    public static readonly MemberRole[] StaffRoles = [.. ActiveMembership.StaffRoles, MemberRole.Auditor];

    /// <summary>
    /// Everybody with a staff role in a club that is not deactivated, with a confirmed email address, not blocked, and who did not switch
    /// the email off (<see cref="NotificationType.ProductUpdate"/>). Each address once.
    /// </summary>
    public static async Task<List<ProductReleaseEmailRecipient>> ForEmail(AppDbContext context, CancellationToken cancellationToken)
    {
        var roles = StaffRoles;
        var staff = await (
            from member in context.ClubMembers.IgnoreQueryFilters()
            join club in context.Clubs.IgnoreQueryFilters() on member.ClubId equals club.Id
            join user in context.Users on member.UserId equals user.Id
            where club.DeactivatedAt == null
                  && user.BlockedAt == null
                  && user.Email != null
                  && user.EmailConfirmed
                  && member.UserRoles.Any(role => roles.Contains(role))
                  // No preference means the default, which is "on" (NotificationPreference.DefaultEmail)
                  && !context.NotificationPreferences.Any(p => p.UserId == user.Id && p.Type == NotificationType.ProductUpdate && !p.Email)
            orderby user.Id
            select new ProductReleaseEmailRecipient(user.Id, user.Email!, user.FirstName, user.LastName, user.Language)
        ).ToListAsync(cancellationToken);

        return staff
            .GroupBy(r => r.Email.Trim().ToLowerInvariant())
            .Select(g => g.First() with { Email = g.Key })
            .ToList();
    }

    /// <summary>The accounts with a staff role in a club that is not deactivated.</summary>
    public static Task<List<int>> StaffUserIds(AppDbContext context, CancellationToken cancellationToken)
    {
        var roles = StaffRoles;
        return (
            from member in context.ClubMembers.IgnoreQueryFilters()
            join club in context.Clubs.IgnoreQueryFilters() on member.ClubId equals club.Id
            join user in context.Users on member.UserId equals user.Id
            where club.DeactivatedAt == null && user.BlockedAt == null && member.UserRoles.Any(role => roles.Contains(role))
            select user.Id
        ).Distinct().ToListAsync(cancellationToken);
    }

    /// <summary>
    /// The accounts behind all members of clubs that are not deactivated; a child without a login is its parent's account, like every
    /// push notification.
    /// </summary>
    public static Task<List<int>> MemberUserIds(AppDbContext context, CancellationToken cancellationToken)
        => (
            from member in context.ClubMembers.IgnoreQueryFilters()
            join club in context.Clubs.IgnoreQueryFilters() on member.ClubId equals club.Id
            join user in context.Users on member.UserId equals user.Id
            where club.DeactivatedAt == null && user.BlockedAt == null
            select user.BelongsToUserId ?? user.Id
        ).Distinct().ToListAsync(cancellationToken);
}

using Bookennis.Api.Business.Clubs;
using Bookennis.Api.Business.Push;
using Bookennis.Api.Data;
using Bookennis.Domain.Notifications;
using Microsoft.EntityFrameworkCore;

namespace Bookennis.Api.Business.Teams;

/// <summary>Tells the members of a team that practice was booked. <b>Push only</b>; the practices are also listed under "My teams".</summary>
public interface ITeamPracticePushNotifier
{
    /// <summary>One push for all dates booked at once, to every member of the team except who booked.</summary>
    Task PracticesBooked(int teamId, IReadOnlyCollection<int> bookingIds, int bookedByUserId, CancellationToken cancellationToken);
}

public class TeamPracticePushNotifier(AppDbContext context, IPushNotificationService pushNotificationService) : ITeamPracticePushNotifier
{
    public async Task PracticesBooked(int teamId, IReadOnlyCollection<int> bookingIds, int bookedByUserId, CancellationToken cancellationToken)
    {
        if (bookingIds.Count == 0)
            return;

        var team = await context.Teams
            .IgnoreQueryFilters()
            .Where(t => t.Id == teamId)
            .Select(t => new { t.ClubId, t.Name, MemberIds = t.Members.Select(m => m.MemberId).ToList() })
            .SingleOrDefaultAsync(cancellationToken);

        if (team is null || team.MemberIds.Count == 0)
            return;

        var first = await (
            from booking in context.Bookings.IgnoreQueryFilters()
            join court in context.Courts.IgnoreQueryFilters() on booking.CourtId equals court.Id
            where bookingIds.Contains(booking.Id)
            orderby booking.Interval.From
            select new { booking.Interval.From, CourtName = court.Name }
        ).FirstOrDefaultAsync(cancellationToken);

        if (first is null)
            return;

        var region = await context.GetClubRegion(team.ClubId, cancellationToken);
        var localStart = region.ToLocalOffset(first.From);
        var more = bookingIds.Count - 1;

        var recipients = await PushRecipients.ForMembers(context, NotificationType.TeamPractice, team.MemberIds, bookedByUserId, cancellationToken);
        await pushNotificationService.Notify(
            recipients,
            region.InCulture(culture => new PushNotification(
                PushTexts.Get(culture, "TeamPractice_Title", team.Name),
                more == 0
                    ? PushTexts.Get(culture, "TeamPractice_Body", first.CourtName, PushTexts.DateAndTime(culture, localStart))
                    : PushTexts.Get(culture, "TeamPracticeSeries_Body", first.CourtName, PushTexts.DateAndTime(culture, localStart), more),
                $"/clubs/{team.ClubId}/my-teams",
                Tag: $"team-practice-{teamId}")),
            cancellationToken);
    }
}

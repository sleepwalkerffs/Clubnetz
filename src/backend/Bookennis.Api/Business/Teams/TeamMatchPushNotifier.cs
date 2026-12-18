using Bookennis.Api.Business.Clubs;
using Bookennis.Api.Business.Push;
using Bookennis.Api.Data;
using Bookennis.Domain.Notifications;
using Microsoft.EntityFrameworkCore;

namespace Bookennis.Api.Business.Teams;

/// <summary>
/// Tells the members of a team (and the parents of its children, through <see cref="PushRecipients"/>) that a match was planned, changed or
/// cancelled. <b>Push only</b>; the matches are also listed under "My teams".
/// </summary>
public interface ITeamMatchPushNotifier
{
    Task MatchPlanned(int matchId, int byUserId, CancellationToken cancellationToken);

    /// <summary>The time, the courts or home/away changed.</summary>
    Task MatchChanged(int matchId, int byUserId, CancellationToken cancellationToken);

    /// <summary>Call before the match is deleted.</summary>
    Task MatchCancelled(int matchId, int byUserId, CancellationToken cancellationToken);

    /// <summary>The captain published the lineup: the whole team gets the names.</summary>
    Task LineupPublished(int matchId, int byUserId, CancellationToken cancellationToken);

    /// <summary>The members of the team who have not said whether they can play.</summary>
    Task AnswerReminder(int matchId, CancellationToken cancellationToken);
}

public class TeamMatchPushNotifier(AppDbContext context, IPushNotificationService pushNotificationService) : ITeamMatchPushNotifier
{
    public Task MatchPlanned(int matchId, int byUserId, CancellationToken cancellationToken)
        => Notify(matchId, byUserId, "TeamMatchPlanned_Title", cancellationToken);

    public Task MatchChanged(int matchId, int byUserId, CancellationToken cancellationToken)
        => Notify(matchId, byUserId, "TeamMatchChanged_Title", cancellationToken);

    public Task MatchCancelled(int matchId, int byUserId, CancellationToken cancellationToken)
        => Notify(matchId, byUserId, "TeamMatchCancelled_Title", cancellationToken);

    public Task LineupPublished(int matchId, int byUserId, CancellationToken cancellationToken)
        => Notify(matchId, byUserId, "TeamMatchLineup_Title", cancellationToken, lineup: true);

    public Task AnswerReminder(int matchId, CancellationToken cancellationToken)
        => Notify(matchId, null, "TeamMatchReminder_Title", cancellationToken, onlyWithoutAnswer: true);

    private async Task Notify(int matchId, int? byUserId, string titleKey, CancellationToken cancellationToken, bool lineup = false, bool onlyWithoutAnswer = false)
    {
        var match = await (
            from teamMatch in context.TeamMatches.IgnoreQueryFilters()
            join team in context.Teams.IgnoreQueryFilters() on teamMatch.TeamId equals team.Id
            where teamMatch.Id == matchId
            select new
            {
                team.ClubId,
                TeamName = team.Name,
                teamMatch.TeamId,
                teamMatch.Opponent,
                teamMatch.IsHome,
                teamMatch.StartsAt,
                MemberIds = team.Members.Select(m => m.MemberId).ToList(),
                Answered = teamMatch.Availabilities.Select(a => a.MemberId).ToList(),
                LineupIds = teamMatch.Lineup.Select(l => l.MemberId).ToList(),
                Lineup = (
                    from entry in teamMatch.Lineup
                    join member in context.ClubMembers.IgnoreQueryFilters() on entry.MemberId equals member.Id
                    join user in context.Users on member.UserId equals user.Id
                    where !entry.IsSubstitute
                    orderby entry.Position
                    select user.FullName).ToList(),
            }
        ).SingleOrDefaultAsync(cancellationToken);

        // The lineup also goes to players who step in from another team
        var memberIds = onlyWithoutAnswer ? match?.MemberIds.Except(match.Answered).ToList()
            : lineup ? match?.MemberIds.Union(match.LineupIds).ToList()
            : match?.MemberIds;
        if (match is null || memberIds is null || memberIds.Count == 0)
            return;

        var region = await context.GetClubRegion(match.ClubId, cancellationToken);
        var localStart = region.ToLocalOffset(match.StartsAt);
        var recipients = await PushRecipients.ForMembers(context, NotificationType.TeamMatch, memberIds, byUserId, cancellationToken);
        await pushNotificationService.Notify(
            recipients,
            region.InCulture(culture => new PushNotification(
                PushTexts.Get(culture, titleKey, match.TeamName),
                lineup
                    ? PushTexts.Get(culture, "TeamMatchLineup_Body", match.Opponent, PushTexts.DateAndTime(culture, localStart), string.Join(", ", match.Lineup))
                    : PushTexts.Get(culture, match.IsHome ? "TeamMatchHome_Body" : "TeamMatchAway_Body", match.Opponent, PushTexts.DateAndTime(culture, localStart)),
                $"/clubs/{match.ClubId}/my-teams",
                Tag: $"team-match-{matchId}")),
            cancellationToken);
    }
}

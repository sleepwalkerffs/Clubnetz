using System.Net;
using Bookennis.Domain.Bookings;
using Bookennis.Domain.Courts;
using Bookennis.Domain.Teams;
using Bookennis.Global.Intervals;
using FluentAssertions;
using FluentAssertions.Execution;
using Xunit;

namespace Bookennis.Api.Tests.Security;

/// <summary>
/// Teams over HTTP: nothing is reachable with an API key, only the people with the team permissions manage teams, the members of a team
/// see it, the players of a team practice can't change or delete it through the bookings, and other clubs' teams are out of reach.
/// </summary>
[Collection(ApiSecurityTestGroup.Name)]
public class TeamSecurityTests(ApiSecurityFixture app)
{
    private static string TeamsOf(SeededClub club) => $"/api/Clubs/{club.Id}/Teams";

    private async Task<ApiResponse> Send(HttpMethod method, string url, SeededUser user, string? body = null)
    {
        var cookie = await app.Login(user);
        return await app.Send(method, url, body: body, configure: request => request.Headers.TryAddWithoutValidation("Cookie", cookie));
    }

    /// <summary>A team of club A with the active plain member in it, and an upcoming practice of the team that member plays in.</summary>
    private Task<(int TeamId, int PracticeId)> SeedTeamWithPractice() => app.Db(async context =>
    {
        var team = new Team(app.ClubA.Id, app.ClubA.SeasonId, $"Team {ApiSecurityFixture.Marker}", Sport.Tennis, false, 0);
        team.AddMembers([app.EnrolledMemberOfA.MemberId]);
        context.Add(team);
        await context.SaveChangesAsync();

        var start = new DateTimeOffset(DateOnly.FromDateTime(DateTime.UtcNow).AddDays(12).ToDateTime(new TimeOnly(9, 0)), TimeSpan.Zero);
        var practice = new Booking(app.ClubA.Id, app.ClubA.CourtId, app.ClubA.PlayModeId, new DateTimeOffsetInterval(start, start.AddHours(2)), TimeZoneInfo.Utc.Id,
            [app.EnrolledMemberOfA.MemberId]);
        practice.MarkAsTeamPractice(team.Id);
        context.Add(practice);
        await context.SaveChangesAsync();
        return (team.Id, practice.Id);
    });

    private string PracticeBody()
    {
        var start = DateTime.UtcNow.Date.AddDays(14).AddHours(9);
        return $$"""{"courtIds":[{{app.ClubA.CourtId}}],"from":"{{start:yyyy-MM-ddTHH:mm:ssZ}}","to":"{{start.AddHours(1):yyyy-MM-ddTHH:mm:ssZ}}","playerIds":[],"dryRun":false}""";
    }

    private static (HttpMethod Method, string Path, string? Body)[] ManagerActions(SeededClub club, int teamId, int memberId) =>
    [
        (HttpMethod.Get, $"{TeamsOf(club)}?seasonId={club.SeasonId}", null),
        (HttpMethod.Post, TeamsOf(club), $$"""{"seasonId":{{club.SeasonId}},"name":"Intruders","sport":0,"isYouth":false}"""),
        (HttpMethod.Put, $"{TeamsOf(club)}/{teamId}", $$"""{"seasonId":{{club.SeasonId}},"name":"Renamed","sport":0,"isYouth":false}"""),
        (HttpMethod.Delete, $"{TeamsOf(club)}/{teamId}?cancelUpcomingPractices=true", null),
        (HttpMethod.Post, $"{TeamsOf(club)}/{teamId}/members", $$"""{"memberIds":[{{memberId}}]}"""),
        (HttpMethod.Delete, $"{TeamsOf(club)}/{teamId}/members/{memberId}", null),
        (HttpMethod.Put, $"{TeamsOf(club)}/{teamId}/captain", $$"""{"memberId":{{memberId}}}"""),
        (HttpMethod.Put, $"{TeamsOf(club)}/{teamId}/practice-windows", """{"windows":[]}"""),
        (HttpMethod.Put, $"{TeamsOf(club)}/order", $$"""{"teamIds":[{{teamId}}]}"""),
    ];

    [Fact]
    public async Task ApiKey_NeverReachesTeams()
    {
        var (teamId, practiceId) = await SeedTeamWithPractice();
        var key = await app.NewKey(app.ClubA);
        var before = await app.Fingerprint(app.ClubA);

        using (new AssertionScope())
        {
            var actions = ManagerActions(app.ClubA, teamId, app.EnrolledMemberOfA.MemberId).Concat(
            [
                (HttpMethod.Get, $"{TeamsOf(app.ClubA)}/mine", null),
                (HttpMethod.Get, $"{TeamsOf(app.ClubA)}/{teamId}/practice", null),
                (HttpMethod.Post, $"{TeamsOf(app.ClubA)}/{teamId}/practices", PracticeBody()),
                (HttpMethod.Delete, $"{TeamsOf(app.ClubA)}/{teamId}/practices/{practiceId}", null),
                (HttpMethod.Post, $"{TeamsOf(app.ClubA)}/{teamId}/practices/{practiceId}/players/{app.EnrolledMemberOfA.MemberId}", null),
            ]);
            foreach (var (method, url, body) in actions)
            {
                var response = await app.Send(method, url, key.Bearer, body);
                response.Status.Should().Be(HttpStatusCode.Unauthorized, $"{method} {url}");
                response.RanAsKey.Should().BeFalse($"{method} {url}");
            }
        }

        (await app.Fingerprint(app.ClubA)).Should().Be(before);
    }

    [Fact]
    public async Task ActiveMemberWithoutTeamPermission_SeesTheOwnTeam_ButManagesNothing()
    {
        var (teamId, _) = await SeedTeamWithPractice();
        var player = app.EnrolledMemberOfA;
        var before = await app.Fingerprint(app.ClubA);

        using (new AssertionScope())
        {
            foreach (var (method, url, body) in ManagerActions(app.ClubA, teamId, player.MemberId))
                (await Send(method, url, player, body)).Status.Should().Be(HttpStatusCode.Forbidden, $"{method} {url}");

            // Not the captain: may not book or cancel practice
            (await Send(HttpMethod.Post, $"{TeamsOf(app.ClubA)}/{teamId}/practices", player, PracticeBody())).Status.Should().Be(HttpStatusCode.Forbidden);

            var mine = await Send(HttpMethod.Get, $"{TeamsOf(app.ClubA)}/mine", player);
            mine.Status.Should().Be(HttpStatusCode.OK);
            mine.Body.Should().Contain($"Team {ApiSecurityFixture.Marker}");
        }

        (await app.Fingerprint(app.ClubA)).Should().Be(before);
    }

    [Fact]
    public async Task PlayerOfATeamPractice_CannotChangeOrDeleteItThroughTheBookings()
    {
        var (_, practiceId) = await SeedTeamWithPractice();
        var player = app.EnrolledMemberOfA;
        var before = await app.Fingerprint(app.ClubA);

        using (new AssertionScope())
        {
            (await Send(HttpMethod.Delete, $"/api/Clubs/{app.ClubA.Id}/Bookings/{practiceId}", player)).Status.Should().Be(HttpStatusCode.Forbidden);
            (await Send(HttpMethod.Put, $"/api/Clubs/{app.ClubA.Id}/Bookings/{practiceId}", player, "{}")).Status.Should().BeOneOf(HttpStatusCode.Forbidden, HttpStatusCode.BadRequest);
        }

        (await app.Fingerprint(app.ClubA)).Should().Be(before);
    }

    [Fact]
    public async Task MemberWhoIsNotActive_DoesNotSeeTeams()
    {
        var response = await Send(HttpMethod.Get, $"{TeamsOf(app.ClubA)}/mine", app.MemberOfA);

        response.Status.Should().Be(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task AdminOfAnotherClub_ReachesNoTeamOfClubA()
    {
        var (teamId, practiceId) = await SeedTeamWithPractice();
        var before = await app.Fingerprint(app.ClubA);

        using (new AssertionScope())
        {
            foreach (var (method, url, body) in ManagerActions(app.ClubA, teamId, app.EnrolledMemberOfA.MemberId))
                (await Send(method, url, app.ClubB.Admin, body)).Status.Should().Be(HttpStatusCode.Forbidden, $"{method} {url}");

            (await Send(HttpMethod.Get, $"{TeamsOf(app.ClubA)}/{teamId}/practice", app.ClubB.Admin)).Status.Should().Be(HttpStatusCode.Forbidden);
            (await Send(HttpMethod.Delete, $"{TeamsOf(app.ClubA)}/{teamId}/practices/{practiceId}", app.ClubB.Admin)).Status.Should().Be(HttpStatusCode.Forbidden);
        }

        (await app.Fingerprint(app.ClubA)).Should().Be(before);
    }

    [Fact]
    public async Task SportsDirector_ManagesTheTeams()
    {
        await SeedTeamWithPractice();

        var board = await Send(HttpMethod.Get, $"{TeamsOf(app.ClubA)}?seasonId={app.ClubA.SeasonId}", app.SportsDirectorOfA);

        board.Status.Should().Be(HttpStatusCode.OK);
        board.Body.Should().Contain($"Team {ApiSecurityFixture.Marker}");
    }

    // ---- Matches ----

    /// <summary>A home match of a team of club A in twelve days with the plain active member in the team.</summary>
    private Task<(int TeamId, int MatchId)> SeedTeamWithMatch() => app.Db(async context =>
    {
        var team = new Team(app.ClubA.Id, app.ClubA.SeasonId, $"Match team {ApiSecurityFixture.Marker}", Sport.Tennis, false, 0);
        team.AddMembers([app.EnrolledMemberOfA.MemberId]);
        context.Add(team);
        await context.SaveChangesAsync();

        var date = DateOnly.FromDateTime(DateTime.UtcNow).AddDays(12);
        var start = new DateTimeOffset(date.ToDateTime(new TimeOnly(9, 0)), TimeSpan.Zero);
        var match = new TeamMatch(team, new TeamMatch.MatchData("TC Gegner", true, start, start.AddHours(6), [app.ClubA.CourtId], app.ClubA.PlayModeId, 4, null, null, null),
            date, date, DateOnly.MinValue, DateOnly.MaxValue);
        context.Add(match);
        await context.SaveChangesAsync();

        var booking = new Booking(app.ClubA.Id, app.ClubA.CourtId, app.ClubA.PlayModeId, new DateTimeOffsetInterval(start, start.AddHours(6)), TimeZoneInfo.Utc.Id);
        booking.MarkAsTeamMatch(team.Id, match.Id);
        context.Add(booking);
        await context.SaveChangesAsync();
        return (team.Id, match.Id);
    });

    private string MatchBody()
    {
        var start = DateTime.UtcNow.Date.AddDays(14).AddHours(9);
        return $$"""{"opponent":"Intruders","isHome":true,"startsAt":"{{start:yyyy-MM-ddTHH:mm:ssZ}}","endsAt":"{{start.AddHours(2):yyyy-MM-ddTHH:mm:ssZ}}","courtIds":[{{app.ClubA.CourtId}}],"playModeId":{{app.ClubA.PlayModeId}},"lineupSize":4,"dryRun":false,"confirmedBookingIdsToRemove":[]}""";
    }

    private (HttpMethod Method, string Path, string? Body)[] MatchManagerActions(int teamId, int matchId) =>
    [
        (HttpMethod.Get, $"{TeamsOf(app.ClubA)}/match-setup?date={DateTime.UtcNow:yyyy-MM-dd}", null),
        (HttpMethod.Get, $"{TeamsOf(app.ClubA)}/{teamId}/matches", null),
        (HttpMethod.Post, $"{TeamsOf(app.ClubA)}/{teamId}/matches", MatchBody()),
        (HttpMethod.Put, $"{TeamsOf(app.ClubA)}/{teamId}/matches/{matchId}", MatchBody()),
        (HttpMethod.Delete, $"{TeamsOf(app.ClubA)}/{teamId}/matches/{matchId}", null),
    ];

    private (HttpMethod Method, string Path, string? Body)[] MatchCaptainActions(int teamId, int matchId) =>
    [
        (HttpMethod.Get, $"{TeamsOf(app.ClubA)}/{teamId}/matches/{matchId}/lineup", null),
        (HttpMethod.Put, $"{TeamsOf(app.ClubA)}/{teamId}/matches/{matchId}/lineup", $$"""{"players":[{{app.EnrolledMemberOfA.MemberId}}],"substitutes":[],"publish":true}"""),
        (HttpMethod.Post, $"{TeamsOf(app.ClubA)}/{teamId}/matches/{matchId}/end", """{"courtIds":[]}"""),
    ];

    [Fact]
    public async Task ApiKey_NeverReachesMatches()
    {
        var (teamId, matchId) = await SeedTeamWithMatch();
        var key = await app.NewKey(app.ClubA);
        var before = await app.Fingerprint(app.ClubA);

        using (new AssertionScope())
        {
            var actions = MatchManagerActions(teamId, matchId).Concat(MatchCaptainActions(teamId, matchId)).Concat(
            [
                (HttpMethod.Put, $"{TeamsOf(app.ClubA)}/{teamId}/matches/{matchId}/answers/{app.EnrolledMemberOfA.MemberId}", """{"answer":0}"""),
                (HttpMethod.Get, $"/api/Clubs/{app.ClubA.Id}/TeamMatches?from={DateTime.UtcNow:yyyy-MM-dd}&to={DateTime.UtcNow.AddDays(20):yyyy-MM-dd}", null),
                (HttpMethod.Get, $"/api/Clubs/{app.ClubA.Id}/TeamMatches/{matchId}", null),
            ]);
            foreach (var (method, url, body) in actions)
            {
                var response = await app.Send(method, url, key.Bearer, body);
                response.Status.Should().Be(HttpStatusCode.Unauthorized, $"{method} {url}");
                response.RanAsKey.Should().BeFalse($"{method} {url}");
            }
        }

        (await app.Fingerprint(app.ClubA)).Should().Be(before);
    }

    [Fact]
    public async Task MemberOfTheTeam_AnswersForThemself_ButPlansAndLeadsNothing()
    {
        var (teamId, matchId) = await SeedTeamWithMatch();
        var player = app.EnrolledMemberOfA;

        using (new AssertionScope())
        {
            foreach (var (method, url, body) in MatchManagerActions(teamId, matchId).Concat(MatchCaptainActions(teamId, matchId)))
                (await Send(method, url, player, body)).Status.Should().Be(HttpStatusCode.Forbidden, $"{method} {url}");

            (await Send(HttpMethod.Put, $"{TeamsOf(app.ClubA)}/{teamId}/matches/{matchId}/answers/{player.MemberId}", player, """{"answer":0}""")).Status.Should().Be(HttpStatusCode.OK);
            (await Send(HttpMethod.Put, $"{TeamsOf(app.ClubA)}/{teamId}/matches/{matchId}/answers/{app.SportsDirectorOfA.MemberId}", player, """{"answer":0}""")).Status.Should().Be(HttpStatusCode.Forbidden);
        }
    }

    [Fact]
    public async Task PlayerOfAMatchCourt_CannotChangeOrDeleteItThroughTheBookings()
    {
        var (_, matchId) = await SeedTeamWithMatch();
        var bookingId = await app.Db(context => Task.FromResult(context.Bookings.Single(b => b.TeamMatchId == matchId).Id));
        var before = await app.Fingerprint(app.ClubA);

        using (new AssertionScope())
        {
            (await Send(HttpMethod.Delete, $"/api/Clubs/{app.ClubA.Id}/Bookings/{bookingId}", app.EnrolledMemberOfA)).Status.Should().Be(HttpStatusCode.Forbidden);
            (await Send(HttpMethod.Put, $"/api/Clubs/{app.ClubA.Id}/Bookings/{bookingId}", app.EnrolledMemberOfA, "{}")).Status.Should().BeOneOf(HttpStatusCode.Forbidden, HttpStatusCode.BadRequest);
        }

        (await app.Fingerprint(app.ClubA)).Should().Be(before);
    }

    [Fact]
    public async Task MatchOverview_EveryMemberOfTheClubSeesIt_OtherClubsDoNot()
    {
        var (_, matchId) = await SeedTeamWithMatch();
        var url = $"/api/Clubs/{app.ClubA.Id}/TeamMatches?from={DateTime.UtcNow:yyyy-MM-dd}&to={DateTime.UtcNow.AddDays(20):yyyy-MM-dd}";

        using (new AssertionScope())
        {
            var active = await Send(HttpMethod.Get, url, app.EnrolledMemberOfA);
            active.Status.Should().Be(HttpStatusCode.OK);
            active.Body.Should().Contain($"Match team {ApiSecurityFixture.Marker}");

            // Not active: sees the matches (without names)
            (await Send(HttpMethod.Get, url, app.MemberOfA)).Status.Should().Be(HttpStatusCode.OK);

            (await Send(HttpMethod.Get, url, app.ClubB.Admin)).Status.Should().Be(HttpStatusCode.Forbidden);

            // One match, the detail view: the same people
            var one = $"/api/Clubs/{app.ClubA.Id}/TeamMatches/{matchId}";
            var detail = await Send(HttpMethod.Get, one, app.EnrolledMemberOfA);
            detail.Status.Should().Be(HttpStatusCode.OK);
            detail.Body.Should().Contain($"Match team {ApiSecurityFixture.Marker}");
            (await Send(HttpMethod.Get, one, app.MemberOfA)).Status.Should().Be(HttpStatusCode.OK);
            (await Send(HttpMethod.Get, one, app.ClubB.Admin)).Status.Should().Be(HttpStatusCode.Forbidden);
            (await Send(HttpMethod.Get, $"/api/Clubs/{app.ClubA.Id}/TeamMatches/{matchId + 100000}", app.EnrolledMemberOfA)).Status.Should().Be(HttpStatusCode.NotFound);
        }
    }

    [Fact]
    public async Task AdminOfAnotherClub_ReachesNoMatchOfClubA()
    {
        var (teamId, matchId) = await SeedTeamWithMatch();
        var before = await app.Fingerprint(app.ClubA);

        using (new AssertionScope())
        {
            foreach (var (method, url, body) in MatchManagerActions(teamId, matchId).Concat(MatchCaptainActions(teamId, matchId)).Where(a => !a.Path.Contains("match-setup")))
                (await Send(method, url, app.ClubB.Admin, body)).Status.Should().Be(HttpStatusCode.Forbidden, $"{method} {url}");
        }

        (await app.Fingerprint(app.ClubA)).Should().Be(before);
    }
}

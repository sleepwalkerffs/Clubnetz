using Bookennis.Api.Business.Demo;
using Bookennis.Api.Data;
using Bookennis.Domain.Clubs;
using Bookennis.Domain.Courts;
using Bookennis.Domain.Members;
using Bookennis.Domain.PlayRequests;
using Bookennis.Domain.User;
using FluentAssertions;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Bookennis.Api.Tests.Business.Demo;

public class DemoResetTests(TestFixture fixture) : TestBase(fixture)
{
    private static readonly DateTimeOffset Now = DateTimeOffset.UtcNow;

    /// <summary>A context of the database of this test without a club: the demo works across both clubs.</summary>
    private AppDbContext CreateContext() => DemoReset.CreateContext(Query(ctx => ctx.Database.GetConnectionString())!);

    [Fact]
    public async Task Run_RefusesADatabaseWithRealUsers()
    {
        await using var context = CreateContext();
        var users = await context.Users.CountAsync();

        var reset = () => DemoReset.Run(context, Now, CancellationToken.None);

        await reset.Should().ThrowAsync<InvalidOperationException>().WithMessage("*not a demo database*");
        await using var check = CreateContext();
        (await check.Users.CountAsync()).Should().Be(users);
        (await check.Clubs.AnyAsync(c => c.Name == DemoContent.Europe.Name)).Should().BeFalse();
    }

    [Fact]
    public async Task Run_FillsAnEmptyDatabaseWithBothClubs_AndAgainEveryTime()
    {
        await using (var context = CreateContext())
            await DemoReset.Wipe(context, CancellationToken.None);

        await using (var context = CreateContext())
            await DemoReset.Run(context, Now, CancellationToken.None);

        var first = await Counts();
        first.Clubs.Should().Be(2);
        first.Bookings.Should().BeGreaterThan(2000);

        // The nightly reset gives the same picture again, nothing is doubled
        await using (var context = CreateContext())
            await DemoReset.Run(context, Now, CancellationToken.None);

        (await Counts()).Should().Be(first);
    }

    [Fact]
    public async Task Seed_GivesEveryPersonaAWorkingAccountAndSomethingToSee()
    {
        await Seed();
        await using var context = CreateContext();
        var hasher = new PasswordHasher<User>();

        var personaEmails = DemoContent.Clubs.SelectMany(c => c.Personas).Select(p => p.Email).Distinct().ToList();
        var personas = await context.Users.Where(u => personaEmails.Contains(u.Email!)).ToListAsync();
        personas.Should().HaveCount(personaEmails.Count);
        foreach (var user in personas)
        {
            user.EmailConfirmed.Should().BeTrue();
            user.LockoutEnabled.Should().BeFalse("the accounts are public, a visitor must not lock them for everybody");
            hasher.VerifyHashedPassword(user, user.PasswordHash!, DemoAccounts.Password).Should().NotBe(PasswordVerificationResult.Failed);
        }

        // Without the User role the Member policy refuses the club profile and the app fails right after login (the clubhouse host had only ClubhouseHost)
        var personaIds = personas.Select(u => u.Id).ToList();
        var personaMembers = await context.ClubMembers.Where(m => personaIds.Contains(m.UserId)).ToListAsync();
        personaMembers.Should().OnlyContain(m => m.UserRoles.Contains(MemberRole.User));

        var demoClubIds = await DemoClubIds(context);
        var demoUsers = await context.ClubMembers.Where(m => demoClubIds.Contains(m.ClubId)).Select(m => m.UserId).Distinct().ToListAsync();
        var emails = await context.Users.Where(u => demoUsers.Contains(u.Id) && u.Email != null).Select(u => u.Email).ToListAsync();
        emails.Should().OnlyContain(e => DemoAccounts.IsDemoEmail(e));

        // One person is a member of both clubs
        var twoClubs = personas.Single(u => u.Email == DemoContent.Europe.Personas.Single(p => p.Persona == DemoPersona.TwoClubs).Email);
        (await context.ClubMembers.CountAsync(m => m.UserId == twoClubs.Id)).Should().Be(2);

        foreach (var content in DemoContent.Clubs)
        {
            var club = await context.Clubs.SingleAsync(c => c.Name == content.Name);
            club.Country.Should().Be(content.Country);
            club.Currency.Should().Be(content.Currency);

            var memberEmail = content.Personas.Single(p => p.Persona == DemoPersona.Member).Email;
            var member = await context.ClubMembers.SingleAsync(m => m.ClubId == club.Id && context.Users.Any(u => u.Id == m.UserId && u.Email == memberEmail));

            // Upcoming matches, an open request of their own and one they were asked for, badges of both seasons, an open clubhouse tab
            var upcoming = await context.BookingPlayers.CountAsync(p => p.MemberId == member.Id && p.Booking.Interval.From > Now);
            upcoming.Should().BeInRange(1, 3);
            (await context.PlayRequests.CountAsync(r => r.ClubId == club.Id && r.Status == PlayRequestStatus.Open)).Should().Be(2);
            (await context.PlayRequests.CountAsync(r => r.RequesterMemberId == member.Id)).Should().Be(1);
            (await context.MemberBadges.CountAsync(b => b.MemberId == member.Id)).Should().BeGreaterThan(4);
            (await context.ClubhouseTabs.CountAsync(t => t.MemberId == member.Id && t.Status == Domain.Clubhouse.ClubhouseTabStatus.Open)).Should().Be(1);

            // Last and current season; in the last two weeks of the year the seed's bookings reach into January, so next year's season is there too
            var today = ClubTimeZone.Today(club.TimeZone, Now);
            var reachesNextYear = today.AddDays(14).Year > today.Year;
            var seasons = await context.Seasons.Where(s => s.ClubId == club.Id).OrderBy(s => s.Period.From).ToListAsync();
            seasons.Should().HaveCount(reachesNextYear ? 3 : 2);
            seasons[0].IsWrappedPublished.Should().BeTrue();
            seasons[1].IsActiveOn(today).Should().BeTrue();
            if (reachesNextYear)
                seasons[2].Period.From.Should().Be(new DateOnly(today.Year + 1, 1, 1));

            (await context.ClubEvents.CountAsync(e => e.ClubId == club.Id && e.StartDate > ClubTimeZone.Today(club.TimeZone, Now))).Should().BeGreaterThan(3);
            (await context.ClubAnnouncements.CountAsync(a => a.ClubId == club.Id)).Should().Be(content.Announcements.Length);
            (await context.MembershipOrders.CountAsync(o => o.ClubId == club.Id)).Should().BeGreaterThan(10);
            (await context.AccountingEntries.CountAsync(e => e.ClubId == club.Id)).Should().BeGreaterThan(10);
            (await context.Families.CountAsync(f => f.ClubId == club.Id)).Should().Be(1);

            // The treasurer has a budget and a receipt with its file that the member sent
            (await context.BudgetLines.CountAsync(l => l.ClubId == club.Id)).Should().BeGreaterThan(5);
            var claim = await context.ExpenseClaims.SingleAsync(c => c.ClubId == club.Id);
            claim.MemberId.Should().Be(member.Id);
            (await context.AccountingReceipts.CountAsync(r => r.ExpenseClaimId == claim.Id)).Should().Be(1);
        }
    }

    [Fact]
    public async Task Seed_GivesTheRunningSeasonTeamsWithPractices_TheMemberCaptainsOne_AndTheParentsChildrenAreTheYouthTeam()
    {
        await Seed();
        await using var context = CreateContext();

        foreach (var content in DemoContent.Clubs)
        {
            var club = await context.Clubs.SingleAsync(c => c.Name == content.Name);
            var today = ClubTimeZone.Today(club.TimeZone, Now);
            var season = await context.Seasons.SingleAsync(s => s.ClubId == club.Id && s.Period.From <= today && today <= s.Period.To);
            var teams = await context.Teams.Include(t => t.Members).Include(t => t.PracticeWindows).Where(t => t.ClubId == club.Id && t.SeasonId == season.Id).OrderBy(t => t.SortOrder).ToListAsync();

            teams.Select(t => t.Name).Should().Equal(content.Teams.Men, content.Teams.Women, content.Teams.Youth);
            teams.Should().OnlyContain(t => t.SeasonId == season.Id && t.PracticeWindows.Count == 1 && t.Members.Count > 0);
            teams.Select(t => t.IsYouth).Should().Equal(false, false, true);

            var memberEmail = content.Personas.Single(p => p.Persona == DemoPersona.Member).Email;
            var member = await context.ClubMembers.SingleAsync(m => m.ClubId == club.Id && context.Users.Any(u => u.Id == m.UserId && u.Email == memberEmail));
            teams[0].CaptainMemberId.Should().Be(member.Id);

            var children = await context.Families.Where(f => f.ClubId == club.Id).SelectMany(f => f.Children).Select(c => c.MemberId).ToListAsync();
            teams[2].Members.Select(m => m.MemberId).Should().BeEquivalentTo(children);
            teams[2].CaptainMemberId.Should().BeNull();

            foreach (var team in teams)
            {
                var practices = await context.Bookings.Include(b => b.Players).Where(b => b.TeamId == team.Id && b.TeamMatchId == null).ToListAsync();
                var window = team.PracticeWindows[0];
                practices.Should().Contain(b => b.Interval.From < Now && b.Players.Count > 0, "who took part is filled in for past practices");
                practices.Should().OnlyContain(b => b.PlayModeId == window.PlayModeId && window.CourtIds.Contains(b.CourtId));
                practices.Should().OnlyContain(b => b.Players.All(p => team.HasMember(p.MemberId)));
            }

            // The member's next practice waits for their "I'm in"
            var nextPractice = await context.Bookings.Include(b => b.Players).Where(b => b.TeamId == teams[0].Id && b.TeamMatchId == null && b.Interval.From > Now).OrderBy(b => b.Interval.From).FirstAsync();
            nextPractice.Players.Should().NotContain(p => p.MemberId == member.Id);
        }
    }

    [Theory]
    [InlineData("2026-11-23T03:00:00Z", "2026-11-23")] // the nightly reset: evening before in the US club, its visitors come on the 23rd too
    [InlineData("2026-12-21T03:00:00Z", "2026-12-21")] // the championship goes on in the next season
    [InlineData("2026-12-31T03:00:00Z", "2026-12-31")]
    [InlineData("2027-01-04T03:00:00Z", "2027-01-04")]
    [InlineData("2027-06-12T02:00:00Z", "2027-06-12")] // summer, a Saturday: outdoor courts
    public async Task Seed_GivesEveryTeamMatches_AndTheCaptainOneThatRunsWhenVisitorsCome(string at, string visitorDay)
    {
        var now = DateTimeOffset.Parse(at, System.Globalization.CultureInfo.InvariantCulture);
        var day = DateOnly.Parse(visitorDay, System.Globalization.CultureInfo.InvariantCulture);
        await using (var seedContext = CreateContext())
            await new DemoSeeder(seedContext, now).Seed(CancellationToken.None);
        await using var context = CreateContext();

        foreach (var content in DemoContent.Clubs)
        {
            var club = await context.Clubs.SingleAsync(c => c.Name == content.Name);
            var seasons = await context.Seasons.Where(s => s.ClubId == club.Id).ToDictionaryAsync(s => s.Id);
            var teams = await context.Teams.Include(t => t.Members).Where(t => t.ClubId == club.Id).ToListAsync();
            var matches = await context.TeamMatches.Include(m => m.Availabilities).Include(m => m.Lineup).Where(m => m.ClubId == club.Id).ToListAsync();
            var bookings = await context.Bookings.Include(b => b.Players).Where(b => b.ClubId == club.Id && b.TeamMatchId != null).ToListAsync();
            var visitorSeason = seasons.Values.Single(s => s.IsActiveOn(day));
            var menTeam = teams.Single(t => t.Name == content.Teams.Men && t.SeasonId == visitorSeason.Id);
            var youthTeam = teams.Single(t => t.Name == content.Teams.Youth && t.SeasonId == visitorSeason.Id);
            var captain = menTeam.CaptainMemberId!.Value;

            foreach (var match in matches)
            {
                var team = teams.Single(t => t.Id == match.TeamId);
                seasons[team.SeasonId].IsActiveOn(DateOnly.FromDateTime(ClubTimeZone.ToLocal(match.StartsAt, club.TimeZone))).Should().BeTrue();
                match.Lineup.Should().OnlyContain(l => team.HasMember(l.MemberId));

                // One booking per court of a home match with the players of the lineup, nothing for an away match
                var booked = bookings.Where(b => b.TeamMatchId == match.Id).ToList();
                booked.Select(b => b.CourtId).Should().BeEquivalentTo(match.CourtIds);
                booked.Should().OnlyContain(b => b.TeamId == team.Id && b.Interval.From == match.StartsAt && b.Interval.To == match.EndsAt);
                if (match.IsHome)
                    booked.SelectMany(b => b.Players.Select(p => p.MemberId)).Should().BeEquivalentTo(match.LineupPlayers());
                else
                    match.Location.Should().NotBeNullOrEmpty();
            }

            matches.Should().Contain(m => m.IsHome).And.Contain(m => !m.IsHome);
            var coming = matches.Where(m => m.StartsAt > ClubTimeZone.At(day.AddDays(1), TimeOnly.MinValue, club.TimeZone)).ToList();
            foreach (var name in new[] { content.Teams.Men, content.Teams.Women, content.Teams.Youth })
                coming.Should().Contain(m => teams.Any(t => t.Id == m.TeamId && t.Name == name), "{0} plays again", name);

            // At noon and in the late afternoon of the visitors' day: the men's captain and the youth sports director can say "We're done"
            var men = matches.Single(m => m.TeamId == menTeam.Id && m.IsRunning(ClubTimeZone.At(day, new TimeOnly(12, 0), club.TimeZone)));
            men.IsRunning(ClubTimeZone.At(day, new TimeOnly(18, 30), club.TimeZone)).Should().BeTrue();
            men.CourtIds.Should().HaveCount(2);
            men.LineupPlayers().Should().HaveCount(6).And.Contain(captain);
            men.LineupPublishedAt.Should().NotBeNull();
            matches.Should().Contain(m => m.TeamId == youthTeam.Id && m.IsRunning(ClubTimeZone.At(day, new TimeOnly(15, 0), club.TimeZone)));

            // The captain's next match: the others answered, the captain has not and picks the lineup
            var next = coming.Where(m => teams.Any(t => t.Id == m.TeamId && t.Name == content.Teams.Men)).MinBy(m => m.StartsAt)!;
            next.Availabilities.Should().HaveCount(7).And.NotContain(a => a.MemberId == captain);
            next.Lineup.Should().BeEmpty();
        }
    }

    [Theory]
    [InlineData("2026-12-21T03:00:00Z")] // a running match on a Monday, evening before in the US club
    [InlineData("2026-12-22T03:00:00Z")] // the youth match lies on the day of the kids' training
    [InlineData("2026-12-23T03:00:00Z")] // the men's match lies on the day of their practice
    [InlineData("2026-12-26T03:00:00Z")] // a Saturday
    [InlineData("2027-06-13T19:00:00Z")] // seeded in the evening (a deployment), in summer
    [InlineData("2026-11-23T10:00:00Z")] // a Monday: the doubles request lands on the Wednesday of the team practice
    [InlineData("2026-12-24T16:00:00Z")] // the bookings reach into the next year
    [InlineData("2027-03-27T09:00:00Z")] // daylight saving starts in Europe the next day
    public async Task Seed_NeverPutsTwoBookingsOnACourtAtOnce_NorAPlayerOnTwoCourts(string at)
    {
        var now = DateTimeOffset.Parse(at, System.Globalization.CultureInfo.InvariantCulture);
        await using (var seedContext = CreateContext())
            await new DemoSeeder(seedContext, now).Seed(CancellationToken.None);
        await using var context = CreateContext();
        var demoClubIds = await DemoClubIds(context);

        var bookings = await context.Bookings
            .Where(b => demoClubIds.Contains(b.ClubId))
            .Select(b => new { b.CourtId, b.Interval.From, b.Interval.To, Players = b.Players.Select(p => p.MemberId).ToList() })
            .ToListAsync();

        foreach (var court in bookings.GroupBy(b => b.CourtId))
        {
            var ordered = court.OrderBy(b => b.From).ToList();
            for (var i = 1; i < ordered.Count; i++)
                ordered[i].From.Should().BeOnOrAfter(ordered[i - 1].To, "court {0} is booked twice", court.Key);
        }

        foreach (var player in bookings.SelectMany(b => b.Players.Select(p => (Player: p, b.From, b.To))).GroupBy(p => p.Player))
        {
            var ordered = player.OrderBy(b => b.From).ToList();
            for (var i = 1; i < ordered.Count; i++)
                ordered[i].From.Should().BeOnOrAfter(ordered[i - 1].To, "member {0} plays twice at once", player.Key);
        }

        // The open requests can be filled: their courts are free and the players who said yes play nowhere else then
        var requests = await context.PlayRequests.Where(r => demoClubIds.Contains(r.ClubId)).Include(r => r.Invitees).ToListAsync();
        foreach (var request in requests)
        {
            bookings.Should().NotContain(b => request.CourtIds.Contains(b.CourtId) && b.From < request.EndsAt && request.StartsAt < b.To);
            var players = request.Invitees.Where(i => i.Status == PlayRequestInviteeStatus.Accepted).Select(i => i.MemberId).Append(request.RequesterMemberId);
            bookings.Should().NotContain(b => b.Players.Any(p => players.Contains(p)) && b.From < request.EndsAt && request.StartsAt < b.To);
        }

        // Every booking lies in a season of its club
        var seasons = await context.Seasons.AsNoTracking().Where(s => demoClubIds.Contains(s.ClubId)).Select(s => s.Period).ToListAsync();
        var lastSeasonEnd = seasons.Max(p => p.To);
        bookings.Should().OnlyContain(b => DateOnly.FromDateTime(b.From.UtcDateTime) <= lastSeasonEnd.AddDays(1));
    }

    [Fact]
    public async Task EnsureOnlyDemoData_KnowsDemoAddressesInAnyCase_AndRefusesEverythingElse()
    {
        await using (var context = CreateContext())
            await DemoReset.Wipe(context, CancellationToken.None);
        await Seed();

        await using (var context = CreateContext())
        {
            await context.Database.ExecuteSqlRawAsync("UPDATE \"AspNetUsers\" SET \"Email\" = upper(\"Email\") WHERE \"Email\" IS NOT NULL");
            await DemoReset.EnsureOnlyDemoData(context, CancellationToken.None);
        }

        // A user without an address who belongs to nobody is not a child of a demo user
        await using (var context = CreateContext())
        {
            var id = await context.Users.Where(u => u.Email == null).Select(u => u.Id).FirstAsync();
            await context.Database.ExecuteSqlRawAsync("UPDATE \"AspNetUsers\" SET \"BelongsToUserId\" = NULL WHERE \"Id\" = {0}", id);
            var check = () => DemoReset.EnsureOnlyDemoData(context, CancellationToken.None);
            await check.Should().ThrowAsync<InvalidOperationException>();
            await context.Database.ExecuteSqlRawAsync("DELETE FROM \"AspNetUsers\" WHERE \"Id\" = {0}", id);
        }

        // Members of a club that is not a demo club, even without any real user
        await using (var context = CreateContext())
        {
            await context.Database.ExecuteSqlRawAsync("UPDATE \"Clubs\" SET \"Name\" = 'TC Real' WHERE \"Name\" = {0}", DemoContent.UnitedStates.Name);
            var check = () => DemoReset.EnsureOnlyDemoData(context, CancellationToken.None);
            await check.Should().ThrowAsync<InvalidOperationException>().WithMessage("*clubs*");
        }
    }

    [Fact]
    public async Task Seed_OnlyLetsPlayersOnCourtsOfTheirSportAndOutdoorCourtsStayEmptyInWinter()
    {
        await Seed();
        await using var context = CreateContext();
        var demoClubIds = await DemoClubIds(context);

        var courts = await context.Courts.Where(c => demoClubIds.Contains(c.ClubId)).ToDictionaryAsync(c => c.Id);
        var sports = await context.MemberSeasons
            .Where(s => context.ClubMembers.Any(m => m.Id == s.MemberId && demoClubIds.Contains(m.ClubId)))
            .Select(s => new { s.MemberId, s.Sports })
            .ToListAsync();
        var sportsOf = sports.GroupBy(s => s.MemberId).ToDictionary(g => g.Key, g => g.First().Sports);

        var bookings = await context.Bookings
            .Where(b => demoClubIds.Contains(b.ClubId))
            .Select(b => new { b.CourtId, b.Interval.From, b.TimeZoneInfoId, Players = b.Players.Select(p => p.MemberId).ToList() })
            .ToListAsync();

        foreach (var booking in bookings)
        {
            var court = courts[booking.CourtId];
            foreach (var player in booking.Players)
                Sports.Covers(sportsOf[player], court.Sport).Should().BeTrue();

            if (!court.IsIndoor)
                ClubTimeZone.ToLocal(booking.From, ClubTimeZone.Get(booking.TimeZoneInfoId)).Month.Should().BeInRange(4, 10);
        }
    }

    private async Task Seed()
    {
        await using var context = CreateContext();
        await new DemoSeeder(context, Now).Seed(CancellationToken.None);
    }

    private static Task<List<int>> DemoClubIds(AppDbContext context)
    {
        var names = DemoContent.Clubs.Select(c => c.Name).ToList();
        return context.Clubs.Where(c => names.Contains(c.Name)).Select(c => c.Id).ToListAsync();
    }

    private async Task<(int Clubs, int Users, int Bookings, int Events, int Tabs)> Counts()
    {
        await using var context = CreateContext();
        return (await context.Clubs.CountAsync(), await context.Users.CountAsync(), await context.Bookings.CountAsync(), await context.ClubEvents.CountAsync(), await context.ClubhouseTabs.CountAsync());
    }
}

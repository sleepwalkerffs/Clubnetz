using Bookennis.Api.Business.Accounting;
using Bookennis.Api.Business.Search;
using Bookennis.Api.Data;
using Bookennis.Api.Tests.Business.ClubEvents;
using Bookennis.Api.Tests.Business.Teams;
using Bookennis.Api.Tests.TestUtils;
using Bookennis.Domain.Billing;
using Bookennis.Domain.ClubAnnouncements;
using Bookennis.Domain.Clubs;
using Bookennis.Domain.Courts;
using Bookennis.Domain.Members;
using Bookennis.Domain.Memberships;
using Bookennis.Domain.Teams;
using Bookennis.Shared.Controller.Accounting;
using Bookennis.Shared.Controller.Search;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Xunit;
using AccountingEntryKind = Bookennis.Shared.Controller.Accounting.AccountingEntryKind;

namespace Bookennis.Api.Tests.Business.Search;

/// <summary>The search of the menu: what it finds, and that it shows nobody more than the pages do.</summary>
public class SearchClubTests(TestFixture fixture) : TestBase(fixture)
{
    private const int ClubId = TestDataSeed.ClubId;
    private static DateOnly Today => TeamSeed.Today;

    private async Task<List<SearchHitDto>> Search(int userId, string? text, bool administrator = false)
        => (await SendAsync(new SearchClub(ClubId, userId, text, administrator))).Hits;

    private Task Grant(params ClubModule[] modules) => QueryAsync(ctx =>
    {
        foreach (var module in modules)
            ctx.Add(new ClubModuleGrant(ClubId, module, ModuleGrantSource.Granted, Today.AddDays(-2), null, null, null));
        return ctx.SaveChangesAsync();
    });

    /// <summary>An active season with three members: Anna and Bella are enrolled, Carla is not.</summary>
    private Task<(int SeasonId, int Anna, int BellaMemberId, int Carla)> AddMembers() => QueryAsync(async ctx =>
    {
        var season = await TeamSeed.AddActiveSeason(ctx);
        var anna = await TeamSeed.AddMember(ctx, "Anna", [MemberRole.User], season.Id);
        var bella = await TeamSeed.AddMember(ctx, "Bella", [MemberRole.User], season.Id);
        var carla = await TeamSeed.AddMember(ctx, "Carla", [MemberRole.User]);
        return (season.Id, anna.UserId, bella.MemberId, carla.UserId);
    });

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData(" a ")]
    public async Task ShortText_FindsNothing(string? text)
    {
        await AddMembers();

        (await Search(TestDataSeed.AdminId, text)).Should().BeEmpty();
    }

    [Fact]
    public async Task Members_ActiveMemberFindsThePlayersOfTheSeason_AdminFindsEveryone()
    {
        var (_, anna, bella, carla) = await AddMembers();
        await Grant(ClubModule.Statistics);

        (await Search(anna, "player")).Select(h => h.Title).Should().Equal("Anna Player", "Bella Player");
        (await Search(anna, "bel PLAY")).Should().ContainSingle().Which.Should().BeEquivalentTo(new { Kind = SearchHitKind.Member, Id = bella, Title = "Bella Player" });
        (await Search(anna, "bella nobody")).Should().BeEmpty("every word has to be found");
        (await Search(TestDataSeed.AdminId, "player")).Should().HaveCount(3);
        (await Search(carla, "player")).Should().BeEmpty("a member who is not active sees no other members");
    }

    [Fact]
    public async Task Members_WithoutTheModuleStatistics_OnlyWhoMayOpenTheMemberList()
    {
        var (_, anna, _, _) = await AddMembers();

        (await Search(anna, "player")).Should().BeEmpty("the profile of a player is part of the module Statistics");
        (await Search(TestDataSeed.AdminId, "player")).Should().NotBeEmpty();
    }

    [Fact]
    public async Task PlaceholdersOfLike_AreOrdinaryCharacters()
    {
        await AddMembers();

        (await Search(TestDataSeed.AdminId, "%%")).Should().BeEmpty();
        (await Search(TestDataSeed.AdminId, "__")).Should().BeEmpty();
    }

    [Fact]
    public async Task HitsAreLimitedPerKind()
    {
        await QueryAsync(async ctx =>
        {
            for (var i = 0; i < SearchClub.HitsPerKind + 2; i++)
                ctx.Add(News($"Sommerfest {i}", DateTimeOffset.UtcNow.AddDays(-i)));
            await ctx.SaveChangesAsync();
        });

        var hits = await Search(TestDataSeed.UserId, "sommerfest");

        hits.Should().HaveCount(SearchClub.HitsPerKind);
        hits[0].Title.Should().Be("Sommerfest 0", "the newest is on top");
    }

    [Fact]
    public async Task News_ExpiredOnesOnlyForWhoManagesThem_AlsoFoundByTheText()
    {
        await QueryAsync(async ctx =>
        {
            ctx.AddRange(News("Platzpflege", DateTimeOffset.UtcNow, body: "Bitte den Schlauch aufrollen"), News("Alter Schlauch", DateTimeOffset.UtcNow.AddDays(-9), expires: Today.AddDays(-3)));
            await ctx.SaveChangesAsync();
        });

        (await Search(TestDataSeed.UserId, "schlauch")).Select(h => (h.Kind, h.Title)).Should().Equal((SearchHitKind.News, "Platzpflege"));
        (await Search(TestDataSeed.AdminId, "schlauch")).Should().HaveCount(2);
    }

    [Fact]
    public async Task Events_ComingOnesFirst()
    {
        await QueryAsync(async ctx =>
        {
            foreach (var days in new[] { -10, 20, 5 })
                await ClubEventSeed.SeedEvent(ctx, ClubEventSeed.Data(Today.AddDays(days)) with { Title = $"Turnier {days}", RegistrationDeadline = null });
        });

        (await Search(TestDataSeed.UserId, "turnier")).Select(h => h.Title).Should().Equal("Turnier 5", "Turnier 20", "Turnier -10");
    }

    [Fact]
    public async Task Teams_AdminFindsAll_PlayersTheirOwn_MatchesAreForEveryMember()
    {
        var (seasonId, anna, bella, carla) = await AddMembers();
        await QueryAsync(async ctx =>
        {
            var team = await TeamSeed.AddTeam(ctx, seasonId, "Damen 1", members: [bella]);
            var annaMemberId = await ctx.ClubMembers.Where(m => m.UserId == anna).Select(m => m.Id).SingleAsync();
            var carlaMemberId = await ctx.ClubMembers.Where(m => m.UserId == carla).Select(m => m.Id).SingleAsync();
            await TeamSeed.AddTeam(ctx, seasonId, "Damen 2", members: [annaMemberId, carlaMemberId]);
            var start = new DateTimeOffset(Today.AddDays(7).ToDateTime(new TimeOnly(10, 0)), TimeSpan.Zero);
            ctx.Add(new TeamMatch(team, new TeamMatch.MatchData("TC Seeblick", false, start, null, [], null, 4, "Runde 1", "Seeweg 1", null),
                Today.AddDays(7), Today.AddDays(7), Today.AddDays(-30), Today.AddDays(300)));
            await ctx.SaveChangesAsync();
        });

        (await Search(TestDataSeed.AdminId, "damen")).Where(h => h.Kind == SearchHitKind.Team).Select(h => h.Title).Should().Equal("Damen 1", "Damen 2");
        (await Search(anna, "damen")).Where(h => h.Kind is SearchHitKind.Team or SearchHitKind.MyTeam)
            .Select(h => (h.Kind, h.Title)).Should().Equal((SearchHitKind.MyTeam, "Damen 2"));

        (await Search(carla, "damen")).Should().OnlyContain(h => h.Kind == SearchHitKind.TeamMatch, "a member who is not active can't open their teams");
        (await Search(carla, "seeblick")).Should().ContainSingle().Which.Should().BeEquivalentTo(
            new { Kind = SearchHitKind.TeamMatch, Title = "Damen 1 – TC Seeblick", Detail = "Seeweg 1", Date = Today.AddDays(7) });
    }

    [Fact]
    public async Task CourtBlockingsAndPlans_OnlyWithPermissionAndModule()
    {
        var (seasonId, anna, _, _) = await AddMembers();
        await QueryAsync(async ctx =>
        {
            ctx.Add(new CourtBlocking(ClubId, new CourtBlocking.BlockingData("Frühling Platzbau", [TestDataSeed.Court1Id], Today.AddDays(2), Today.AddDays(3),
                new TimeOnly(8, 0), new TimeOnly(12, 0), "Europe/Vienna", null, null)));
            ctx.Add(new MembershipPlan(ClubId, seasonId, new MembershipPlan.PlanData("Frühling Vollmitglied", null, 12_000, 1, false, null, null, false, false, false, true, null, null, true), 1));
            await ctx.SaveChangesAsync();
        });

        (await Search(anna, "frühling")).Should().BeEmpty();
        (await Search(TestDataSeed.AdminId, "frühling")).Select(h => h.Kind).Should().Equal(SearchHitKind.CourtBlocking);

        await Grant(ClubModule.MemberManagement);
        (await Search(TestDataSeed.AdminId, "frühling")).Select(h => (h.Kind, h.AmountCents)).Should()
            .Equal((SearchHitKind.CourtBlocking, null), (SearchHitKind.MembershipPlan, 12_000));
        (await Search(anna, "frühling")).Should().BeEmpty();
    }

    [Fact]
    public async Task Accounting_OnlyWithPermissionAndModule()
    {
        var (_, anna, _, _) = await AddMembers();
        var now = new DateTimeOffset(2026, 5, 4, 10, 0, 0, TimeSpan.Zero);
        await SendAsync(new SetUpAccounting(ClubId, new SetUpAccountingModel { FiscalYearStartMonth = 1, FirstYear = 2026 }, now));
        var basics = await SendAsync(new GetAccounting(ClubId, TestDataSeed.AdminId, true, false));
        var category = basics.Categories.Single(c => c.Number == "4400").Id;
        await SendAsync(new CreateInvoice(ClubId, new SaveInvoiceModel
        {
            RecipientName = "Autohaus Muster", Subject = "Bandenwerbung", InvoiceDate = new DateOnly(2026, 5, 4), DueDate = new DateOnly(2026, 5, 18),
            Lines = [new SaveInvoiceLineModel { Text = "Bande", Quantity = 1, UnitPriceCents = 40_000, CategoryId = category }],
        }, now));
        await SendAsync(new CreateAccountingEntry(ClubId, TestDataSeed.AdminId, new SaveAccountingEntryModel
        {
            Date = new DateOnly(2026, 5, 5), Text = "Spende", CounterpartyName = "Autohaus Muster", Kind = AccountingEntryKind.Booking,
            MoneyAccountId = basics.MoneyAccounts.First().Id, Lines = [new SaveAccountingEntryLineModel { CategoryId = category, AmountCents = 5_000 }],
        }, now));

        (await Search(TestDataSeed.AdminId, "autohaus")).Should().BeEmpty("the club has no accounting");

        await Grant(ClubModule.Accounting);
        (await Search(TestDataSeed.AdminId, "autohaus muster")).Select(h => (h.Kind, h.Title, h.AmountCents)).Should()
            .Equal((SearchHitKind.Invoice, "Autohaus Muster", 40_000), (SearchHitKind.AccountingEntry, "Spende", 5_000));
        (await Search(anna, "autohaus")).Should().BeEmpty();
    }

    [Fact]
    public async Task NoMember_FindsNothing_ExceptAnAdministratorInSupportMode()
    {
        await AddMembers();

        (await Search(999_999, "player")).Should().BeEmpty();
        (await Search(999_999, "player", administrator: true)).Should().HaveCount(3);
    }

    [Fact]
    public async Task ContentOfOtherClubs_IsNotFound()
    {
        await QueryAsync(async ctx =>
        {
            var other = new Club("Other club", new(new TimeOnly(7, 0), new TimeOnly(22, 0)), new(new TimeOnly(18, 0), new TimeOnly(20, 0)), []);
            ctx.Add(other);
            await ctx.SaveChangesAsync();
            ctx.Add(new ClubAnnouncement(other.Id, null, new ClubAnnouncement.AnnouncementData("Geheimnis", "Text", false, null), DateTimeOffset.UtcNow));
            await ctx.SaveChangesAsync();
        });

        (await Search(TestDataSeed.AdminId, "geheimnis")).Should().BeEmpty();
    }

    private static ClubAnnouncement News(string title, DateTimeOffset at, string body = "Text", DateOnly? expires = null)
        => new(ClubId, null, new ClubAnnouncement.AnnouncementData(title, body, false, expires), at);
}

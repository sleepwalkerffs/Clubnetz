using System.Globalization;
using Bookennis.Api.Business.Admin;
using Bookennis.Api.Business.ClubEmails;
using Bookennis.Api.Business.Clubs;
using Bookennis.Api.Business.CourtSales;
using Bookennis.Api.Business.Notifications;
using Bookennis.Api.Tests.TestUtils;
using Bookennis.Domain.Clubs.EmailTemplates;
using Bookennis.Domain.Courts;
using Bookennis.Domain.User;
using Bookennis.Global.Intervals;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Xunit;
using CourtTerm = Bookennis.Shared.Controller.Shared.CourtTerm;
using SharedSport = Bookennis.Shared.Controller.Shared.Sport;

namespace Bookennis.Api.Tests.Business.Clubs;

/// <summary>The main sport of a club: its play modes, the sport of new courts and the words (courts or tables) of its emails.</summary>
public class MainSportTests(TestFixture fixture) : TestBase(fixture)
{
    private static readonly TimeOnlyInterval Opening = new(new TimeOnly(8, 0), new TimeOnly(22, 0));
    private static readonly TimeOnlyInterval Prime = new(new TimeOnly(17, 0), new TimeOnly(20, 0));

    [Fact]
    public async Task CreateAdminClub_Billiards_GetsPoolAndSnooker()
    {
        ClearTenantId();
        var clubId = await SendAsync(new CreateAdminClub("Queue & Co", Opening, Prime, null, MainSport: Sport.Billiards));

        SetTenantId(clubId);
        var club = await QueryAsync(ctx => ctx.Clubs.Include(c => c.PlayModes).SingleAsync(c => c.Id == clubId));
        club.MainSport.Should().Be(Sport.Billiards);
        club.PlayModes.Select(p => p.Name).Should().BeEquivalentTo("Pool", "Snooker");
        club.PlayModes.Should().OnlyContain(p => p.FixedPlayerCount == null, "one to four players share a pool table");
    }

    [Fact]
    public async Task CreateAdminClub_Tennis_InTheUnitedStates_GetsEnglishSinglesAndDoubles()
    {
        ClearTenantId();
        var clubId = await SendAsync(new CreateAdminClub("Riverside Tennis", Opening, Prime, null, Domain.User.Country.UnitedStates, "America/New_York", "usd"));

        SetTenantId(clubId);
        var club = await QueryAsync(ctx => ctx.Clubs.Include(c => c.PlayModes).SingleAsync(c => c.Id == clubId));
        club.MainSport.Should().Be(Sport.Tennis);
        club.PlayModes.Select(p => (p.Name, p.FixedPlayerCount)).Should().BeEquivalentTo([("Singles", (int?)2), ("Doubles", (int?)4)]);
    }

    [Theory]
    [InlineData(Sport.Tennis, "Einzel", "Doppel")]
    [InlineData(Sport.Padel, "Padel")]
    [InlineData(Sport.Squash, "Einzel")]
    [InlineData(Sport.Badminton, "Einzel", "Doppel")]
    [InlineData(Sport.Pickleball, "Doppel", "Einzel")]
    [InlineData(Sport.TableTennis, "Einzel", "Doppel")]
    public void SportDefaults_EverySportHasPlayModes(Sport sport, params string[] names)
        => SportDefaults.PlayModes(sport, Domain.User.Country.Austria).Select(p => p.Name).Should().Equal(names);

    [Fact]
    public async Task AddCourt_WithoutSport_IsForTheMainSport_AndIndoorsForAnIndoorSport()
    {
        await QueryAsync(async ctx =>
        {
            (await ctx.Clubs.SingleAsync()).SetMainSport(Sport.TableTennis);
            await ctx.SaveChangesAsync();
        });

        var tableId = await SendAsync(new AddCourt("Tisch 1", "T1"));
        var outdoorId = await SendAsync(new AddCourt("Tisch draußen", "T2", IsIndoor: false));
        var tennisId = await SendAsync(new AddCourt("Platz 1", "P1", Sport: Sport.Tennis));

        var courts = await QueryAsync(ctx => ctx.Courts.Where(c => c.Id == tableId || c.Id == outdoorId || c.Id == tennisId).ToDictionaryAsync(c => c.Id));
        courts[tableId].Sport.Should().Be(Sport.TableTennis);
        courts[tableId].IsIndoor.Should().BeTrue();
        courts[outdoorId].IsIndoor.Should().BeFalse("the admin decided");
        courts[tennisId].Sport.Should().Be(Sport.Tennis);
        courts[tennisId].IsIndoor.Should().BeFalse();
    }

    [Fact]
    public async Task AdminAddCourt_IsForTheMainSport()
    {
        var clubId = await QueryAsync(async ctx =>
        {
            var club = await ctx.Clubs.SingleAsync();
            club.SetMainSport(Sport.Billiards);
            await ctx.SaveChangesAsync();
            return club.Id;
        });

        ClearTenantId();
        await SendAsync(new AdminAddCourt(clubId, "Tisch 9", "T9", 9));

        var table = await QueryAsync(ctx => ctx.Courts.IgnoreQueryFilters().SingleAsync(c => c.ClubId == clubId && c.Alias == "T9"));
        table.Sport.Should().Be(Sport.Billiards);
        table.IsIndoor.Should().BeTrue();
    }

    [Fact]
    public void DefaultEmailTemplates_SpeakOfTables_ForClubsThatPlayAtTables()
    {
        ClubEmailDefaultTemplates.Get(ClubEmailType.CourtPurchaseConfirmed, Language.German, CourtTerm.Table).Subject.Should().StartWith("Dein Tisch");
        ClubEmailDefaultTemplates.Get(ClubEmailType.CourtPurchaseConfirmed, Language.German).Subject.Should().StartWith("Dein Platz");
        // A template without a table variant is the same for every club
        ClubEmailDefaultTemplates.Get(ClubEmailType.Invoice, Language.English, CourtTerm.Table)
            .Should().Be(ClubEmailDefaultTemplates.Get(ClubEmailType.Invoice, Language.English));
    }

    [Fact]
    public async Task UpdateClubInformation_ChangesTheMainSportOnlyWhenSent()
    {
        var club = await QueryAsync(ctx => ctx.Clubs.SingleAsync());

        await SendAsync(new UpdateClubInformation(club.Id, club.OpeningHours, club.PrimeTimeSettings, club.BookingGracePeriodInMinutes, MainSport: Sport.Billiards));
        (await SendAsync(new GetClubInformation(club.Id))).MainSport.Should().Be(SharedSport.Billiards);

        await SendAsync(new UpdateClubInformation(club.Id, club.OpeningHours, club.PrimeTimeSettings, club.BookingGracePeriodInMinutes));
        (await SendAsync(new GetClubInformation(club.Id))).MainSport.Should().Be(SharedSport.Billiards, "older clients don't send it");
    }

    [Fact]
    public async Task ClubRegion_CarriesTheTermOfTheMainSport()
    {
        var clubId = await QueryAsync(async ctx =>
        {
            var club = await ctx.Clubs.SingleAsync();
            club.SetMainSport(Sport.Billiards);
            await ctx.SaveChangesAsync();
            return club.Id;
        });

        (await QueryAsync(ctx => ctx.GetClubRegion(clubId, CancellationToken.None))).Term.Should().Be(CourtTerm.Table);
        (await QueryAsync(ctx => ctx.GetClubRegions([clubId], CancellationToken.None)))[clubId].Term.Should().Be(CourtTerm.Table);
    }

    [Fact]
    public void NotificationTexts_UseTheTableVariant_AndFallBackToTheCourtText()
    {
        var german = CultureInfo.GetCultureInfo("de-AT");

        NotificationTexts.Get(german, CourtTerm.Table, "CourtPurchase_Compensated_CourtInactive").Should().Contain("Tisch");
        NotificationTexts.Get(german, CourtTerm.Court, "CourtPurchase_Compensated_CourtInactive").Should().Contain("Platz");
        CourtPurchaseTexts.Credits(0, CultureInfo.GetCultureInfo("en"), CourtTerm.Table).Should().Contain("table");
        // A text without a variant is the same for every club
        NotificationTexts.Get(german, CourtTerm.Table, "CourtPurchase_Credits_One").Should().Be(NotificationTexts.Get(german, "CourtPurchase_Credits_One"));
    }
}

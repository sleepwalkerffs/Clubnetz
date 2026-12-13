using Bookennis.Api.Business.Clubs;
using Bookennis.Api.Config;
using Bookennis.Api.Data;
using Bookennis.Domain.Billing;
using Bookennis.Domain.Courts;
using Bookennis.Domain.Exceptions;
using Bookennis.Domain.Members;
using Bookennis.Domain.User;
using Bookennis.Global.Intervals;
using FluentAssertions;
using Fusonic.Extensions.Email;
using Fusonic.Extensions.Mediator;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using NSubstitute;
using Xunit;

namespace Bookennis.Api.Tests.Business.Clubs;

public class RegisterClubTests(TestFixture fixture) : PlatformTestBase(fixture)
{
    private static readonly DateOnly Today = DateOnly.FromDateTime(DateTime.UtcNow);

    private static RegisterClub Registration(int userId, Sport sport = Sport.Tennis, Country country = Country.Austria, int courts = 3) => new(
        userId,
        "  TC Neuland  ",
        sport,
        country,
        country == Country.UnitedStates ? "America/New_York" : "Europe/Vienna",
        country == Country.UnitedStates ? "usd" : "eur",
        new TimeOnlyInterval(new TimeOnly(8, 0), new TimeOnly(22, 0)),
        new TimeOnlyInterval(new TimeOnly(17, 0), new TimeOnly(20, 0)),
        courts,
        Today.AddDays(10),
        Today.AddDays(200),
        150,
        "Excel",
        "+43 660 1234567");

    private async Task<int> AddUser(string email, bool confirmed = true)
        => await QueryAsync(async ctx =>
        {
            var user = new User(email, email, "Rita", "Register", new DateOnly(1985, 5, 5), Gender.Female) { EmailConfirmed = confirmed };
            ctx.Add(user);
            await ctx.SaveChangesAsync();
            return user.Id;
        });

    [Fact]
    public async Task RegisterClub_CreatesClubWithCourtsSeasonTrialAndTheUserAsAdmin()
    {
        var userId = await AddUser("rita@test.com");
        var notifier = GetInstance<IClubRegistrationNotifier>();
        notifier.ClearReceivedCalls();

        var clubId = await SendAsync(Registration(userId));

        SetTenantId(clubId);
        var club = await QueryAsync(ctx => ctx.Clubs.Include(c => c.PlayModes).Include(c => c.Seasons).SingleAsync(c => c.Id == clubId));
        club.Name.Should().Be("TC Neuland");
        club.MainSport.Should().Be(Sport.Tennis);
        club.TimeZoneId.Should().Be("Europe/Vienna");
        club.PlayModes.Select(p => p.Name).Should().Equal("Einzel", "Doppel");
        club.Seasons.Should().ContainSingle().Which.Period.Should().Be(new DateOnlyInterval(Today.AddDays(10), Today.AddDays(200)));

        var courts = await QueryAsync(ctx => ctx.Courts.Where(c => c.ClubId == clubId).OrderBy(c => c.SortOrder).ToListAsync());
        courts.Select(c => c.Name).Should().Equal("Platz 1", "Platz 2", "Platz 3");
        courts.Select(c => c.Alias).Should().Equal("1", "2", "3");
        courts.Should().OnlyContain(c => c.Sport == Sport.Tennis && !c.IsIndoor);

        var member = await QueryAsync(ctx => ctx.ClubMembers.SingleAsync(m => m.ClubId == clubId));
        member.UserId.Should().Be(userId);
        member.UserRoles.Should().Equal(MemberRole.Admin);

        var grant = await QueryAsync(ctx => ctx.ClubModuleGrants.SingleAsync(g => g.ClubId == clubId));
        grant.Should().BeEquivalentTo(new { Module = ClubModule.Basis, Source = ModuleGrantSource.Trial }, o => o.ExcludingMissingMembers());
        grant.ValidUntil.Should().Be(grant.ValidFrom.AddDays(ClubCreation.TrialDays - 1));

        await notifier.Received(1).ClubRegistered(Arg.Is<Domain.Clubs.Club>(c => c.Id == clubId), Arg.Is<User>(u => u.Id == userId),
            Arg.Is<RegisterClub>(r => r.MemberCount == 150 && r.CurrentSystem == "Excel"), grant.ValidUntil!.Value, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task RegisterClub_TableSportInTheUnitedStates_GetsEnglishTablesIndoors()
    {
        var userId = await AddUser("pool@test.com");

        var clubId = await SendAsync(Registration(userId, Sport.Billiards, Country.UnitedStates, courts: 2));

        var courts = await QueryAsync(ctx => ctx.Courts.Where(c => c.ClubId == clubId).OrderBy(c => c.SortOrder).ToListAsync());
        courts.Select(c => c.Name).Should().Equal("Table 1", "Table 2");
        courts.Should().OnlyContain(c => c.Sport == Sport.Billiards && c.IsIndoor);
        var club = await QueryAsync(ctx => ctx.Clubs.SingleAsync(c => c.Id == clubId));
        club.Currency.Should().Be("usd");
    }

    [Fact]
    public async Task RegisterClub_OpenUntilMidnight_IsAllowed()
    {
        var userId = await AddUser("late@test.com");
        var request = Registration(userId) with
        {
            OpeningHours = new TimeOnlyInterval(new TimeOnly(7, 0), TimeOnlyInterval.EndOfDay),
            PrimeTimeHours = new TimeOnlyInterval(new TimeOnly(18, 0), TimeOnlyInterval.EndOfDay),
        };

        var clubId = await SendAsync(request);

        clubId.Should().BeGreaterThan(0);
    }

    [Fact]
    public async Task RegisterClub_EmailNotConfirmed_IsRefused()
    {
        var userId = await AddUser("unconfirmed@test.com", confirmed: false);

        var act = () => SendAsync(Registration(userId));

        (await act.Should().ThrowAsync<PreconditionException>()).Which.ErrorCode.Should().Be(nameof(RegisterClub.ErrorCode.ClubRegistrationEmailNotConfirmed));
    }

    [Fact]
    public async Task RegisterClub_SecondClubWithinAWeek_IsRefused()
    {
        var userId = await AddUser("twice@test.com");
        await SendAsync(Registration(userId));

        var act = () => SendAsync(Registration(userId) with { Name = "TC Zweiter" });

        (await act.Should().ThrowAsync<PreconditionException>()).Which.ErrorCode.Should().Be(nameof(RegisterClub.ErrorCode.ClubRegistrationTooSoon));
        (await QueryAsync(ctx => ctx.Clubs.CountAsync(c => c.Name == "TC Zweiter"))).Should().Be(0);
    }

    [Fact]
    public async Task RegisterClub_MemberOfOtherClubs_MayRegister()
    {
        var userId = await AddUser("member@test.com");
        await QueryAsync(async ctx =>
        {
            ctx.Add(new ClubMember(userId, TestDataSeed.ClubId, [MemberRole.User]));
            await ctx.SaveChangesAsync();
            return 0;
        });

        var clubId = await SendAsync(Registration(userId));

        clubId.Should().NotBe(TestDataSeed.ClubId);
    }

    public static TheoryData<string, Func<RegisterClub, RegisterClub>> InvalidRequests => new()
    {
        { "Name", r => r with { Name = " " } },
        { "Name", r => r with { Name = new string('a', RegisterClub.MaxNameLength + 1) } },
        { "CourtCount", r => r with { CourtCount = 0 } },
        { "CourtCount", r => r with { CourtCount = RegisterClub.MaxCourts + 1 } },
        { "OpeningHours", r => r with { OpeningHours = new TimeOnlyInterval(new TimeOnly(10, 0), new TimeOnly(10, 0)) } },
        { "PrimeTimeHours", r => r with { PrimeTimeHours = new TimeOnlyInterval(new TimeOnly(7, 0), new TimeOnly(9, 0)) } },
        { "Season", r => r with { SeasonEnd = r.SeasonStart } },
        { "Season", r => r with { SeasonEnd = r.SeasonStart.AddYears(1).AddDays(1) } },
        { "Season", r => r with { SeasonStart = Today.AddYears(-1), SeasonEnd = Today.AddDays(-1) } },
        { "MemberCount", r => r with { MemberCount = -1 } },
        { "ContactPhone", r => r with { ContactPhone = new string('1', RegisterClub.MaxPhoneLength + 1) } },
        { "CurrentSystem", r => r with { CurrentSystem = new string('x', RegisterClub.MaxTextLength + 1) } },
    };

    [Theory]
    [MemberData(nameof(InvalidRequests))]
    public async Task RegisterClub_InvalidAnswers_AreRefusedWithTheField(string field, Func<RegisterClub, RegisterClub> change)
    {
        var userId = await AddUser($"invalid-{Guid.NewGuid():N}@test.com");

        var act = () => SendAsync(change(Registration(userId)));

        var error = (await act.Should().ThrowAsync<PreconditionException>()).Which;
        error.ErrorCode.Should().Be(nameof(RegisterClub.ErrorCode.ClubRegistrationInvalid));
        error.ErrorDetails.Should().Equal(field);
    }

    [Fact]
    public async Task Notifier_WithoutSupportMailbox_WelcomesTheUserAndTellsThePlatformAdministrators()
    {
        var (userId, adminId) = await QueryAsync<(int, int)>(async ctx =>
        {
            var user = new User("new.admin@test.com", "new.admin@test.com", "Rita", "Register", new DateOnly(1985, 5, 5), Gender.Female, language: Language.German)
                { EmailConfirmed = true };
            var platform = new User("platform@test.com", "platform@test.com", "Pia", "Platform", new DateOnly(1980, 1, 1), Gender.Female, language: Language.English)
                { EmailConfirmed = true };
            ctx.AddRange(user, platform);
            await ctx.SaveChangesAsync();
            ctx.UserRoles.Add(new IdentityUserRole<int> { UserId = platform.Id, RoleId = (int)UserRoles.Administrator });
            await ctx.SaveChangesAsync();
            return (user.Id, platform.Id);
        });
        var registration = Registration(userId);
        var trialEnd = Today.AddDays(29);

        var mediator = Substitute.For<IMediator>();
        await ScopedAsync(async () =>
        {
            var context = GetInstance<AppDbContext>();
            var club = await context.Clubs.SingleAsync(c => c.Id == TestDataSeed.ClubId);
            var user = await context.Users.SingleAsync(u => u.Id == userId);
            await new ClubRegistrationNotifier(context, mediator, Settings(supportEmail: null)).ClubRegistered(club, user, registration, trialEnd, CancellationToken.None);
        });

        var emails = mediator.ReceivedCalls().Select(call => call.GetArguments()[0]).OfType<SendEmail>().ToList();
        var welcome = emails.Should().ContainSingle(e => e.Recipient == "new.admin@test.com").Subject;
        welcome.Culture.TwoLetterISOLanguageName.Should().Be("de");
        var welcomeModel = welcome.ViewModel.Should().BeOfType<Api.Business.Billing.BillingEmailViewModel>().Subject;
        welcomeModel.Greeting.Should().Be("Hallo Rita,");
        welcomeModel.Paragraphs[0].Should().Contain(trialEnd.ToString("d", welcome.Culture), "the welcome tells when the trial ends");
        welcomeModel.ButtonUrl.Should().EndWith($"/clubs/{TestDataSeed.ClubId}/profile");
        welcome.ReplyTo.Should().NotBeNullOrEmpty("replies to the welcome reach a platform administrator");

        var news = emails.Should().ContainSingle(e => e.Recipient == "platform@test.com").Subject;
        var newsModel = news.ViewModel.Should().BeOfType<Api.Business.Billing.BillingEmailViewModel>().Subject;
        newsModel.Paragraphs[0].Should().Contain("Rita Register").And.Contain("new.admin@test.com");
        newsModel.Notes.Should().Contain(["Members: 150", "Current system: Excel", "Phone: +43 660 1234567", "Sport: 3 × Tennis", "Country: Austria"]);
        newsModel.ButtonUrl.Should().EndWith($"/admin/clubs/{TestDataSeed.ClubId}");
        news.ReplyTo.Should().Be("new.admin@test.com", "the platform administrator answers whoever registered");
        adminId.Should().BeGreaterThan(0);
    }

    [Fact]
    public async Task Notifier_WithSupportMailbox_TellsSupportAndNotThePlatformAdministrators()
    {
        var userId = await QueryAsync(async ctx =>
        {
            var user = new User("support.case@test.com", "support.case@test.com", "Sam", "Signup", new DateOnly(1985, 5, 5), Gender.Male, language: Language.English)
                { EmailConfirmed = true };
            var platform = new User("platform2@test.com", "platform2@test.com", "Pia", "Platform", new DateOnly(1980, 1, 1), Gender.Female)
                { EmailConfirmed = true };
            ctx.AddRange(user, platform);
            await ctx.SaveChangesAsync();
            ctx.UserRoles.Add(new IdentityUserRole<int> { UserId = platform.Id, RoleId = (int)UserRoles.Administrator });
            await ctx.SaveChangesAsync();
            return user.Id;
        });

        var mediator = Substitute.For<IMediator>();
        await ScopedAsync(async () =>
        {
            var context = GetInstance<AppDbContext>();
            var club = await context.Clubs.SingleAsync(c => c.Id == TestDataSeed.ClubId);
            var user = await context.Users.SingleAsync(u => u.Id == userId);
            await new ClubRegistrationNotifier(context, mediator, Settings(" support@clubnetz.test ")).ClubRegistered(club, user, Registration(userId), Today.AddDays(29), CancellationToken.None);
        });

        var emails = mediator.ReceivedCalls().Select(call => call.GetArguments()[0]).OfType<SendEmail>().ToList();
        emails.Select(e => e.Recipient).Should().BeEquivalentTo(["support.case@test.com", "support@clubnetz.test"]);
        emails.Single(e => e.Recipient == "support.case@test.com").ReplyTo.Should().Be("support@clubnetz.test", "replies to the welcome reach support");
        var news = emails.Single(e => e.Recipient == "support@clubnetz.test");
        news.Culture.TwoLetterISOLanguageName.Should().Be("de");
        news.ReplyTo.Should().Be("support.case@test.com", "support answers whoever registered");
        news.ViewModel.Should().BeOfType<Api.Business.Billing.BillingEmailViewModel>().Which.Paragraphs.Should().HaveCount(1, "no warning without a deactivated club");
    }

    [Fact]
    public async Task Notifier_RegistrantRunsADeactivatedClub_WarnsSupport()
    {
        var userId = await QueryAsync(async ctx =>
        {
            var user = new User("flagged@test.com", "flagged@test.com", "Fred", "Flagged", new DateOnly(1985, 5, 5), Gender.Male) { EmailConfirmed = true };
            ctx.Add(user);
            await ctx.SaveChangesAsync();
            ctx.ClubMembers.Add(new ClubMember(user.Id, TestDataSeed.ClubId, [MemberRole.Admin]));
            (await ctx.Clubs.SingleAsync(c => c.Id == TestDataSeed.ClubId)).Deactivate();
            await ctx.SaveChangesAsync();
            return user.Id;
        });

        var mediator = Substitute.For<IMediator>();
        await ScopedAsync(async () =>
        {
            var context = GetInstance<AppDbContext>();
            var club = await context.Clubs.SingleAsync(c => c.Id == TestDataSeed.ClubId);
            var user = await context.Users.SingleAsync(u => u.Id == userId);
            await new ClubRegistrationNotifier(context, mediator, Settings("support@clubnetz.test")).ClubRegistered(club, user, Registration(userId), Today.AddDays(29), CancellationToken.None);
        });

        var emails = mediator.ReceivedCalls().Select(call => call.GetArguments()[0]).OfType<SendEmail>().ToList();
        var news = emails.Single(e => e.Recipient == "support@clubnetz.test").ViewModel.Should().BeOfType<Api.Business.Billing.BillingEmailViewModel>().Subject;
        news.Paragraphs.Should().HaveCount(2);
        news.Paragraphs[1].Should().StartWith("⚠️ Achtung").And.Contain("TestClub");
        var welcome = emails.Single(e => e.Recipient == "flagged@test.com").ViewModel.Should().BeOfType<Api.Business.Billing.BillingEmailViewModel>().Subject;
        welcome.Paragraphs.Should().NotContain(p => p.Contains("⚠️"), "the registrant is not told");
    }

    private AppSettings Settings(string? supportEmail)
        => new() { AppUrl = GetInstance<AppSettings>().AppUrl, Platform = new PlatformSettings { SupportEmail = supportEmail } };
}

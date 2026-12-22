using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Text;
using Bookennis.Api.Data;
using Bookennis.Api.Infrastructure.Identity;
using Bookennis.Domain.Accounting;
using Bookennis.Domain.Billing;
using Bookennis.Domain.Bookings;
using Bookennis.Domain.ClubAnnouncements;
using Bookennis.Domain.ClubEvents;
using Bookennis.Domain.Clubhouse;
using Bookennis.Domain.Clubs;
using Bookennis.Domain.Clubs.ApiKeys;
using Bookennis.Domain.Courts;
using Bookennis.Domain.CourtSales;
using Bookennis.Domain.Exceptions;
using Bookennis.Domain.Families;
using Bookennis.Domain.Members;
using Bookennis.Domain.Memberships;
using Bookennis.Domain.PlayRequests;
using Bookennis.Domain.Teams;
using Bookennis.Domain.User;
using Bookennis.Global.Intervals;
using FluentAssertions;
using Fusonic.Extensions.UnitTests;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.IdentityModel.JsonWebTokens;
using Npgsql;
using Xunit;

namespace Bookennis.Api.Tests.Security;

[CollectionDefinition(Name)]
public class ApiSecurityTestGroup : ICollectionFixture<ApiSecurityFixture>
{
    public const string Name = "API security";
}

/// <summary>
/// Starts the real app (the whole pipeline of <c>Program.cs</c> in the Production environment) in memory against its own database
/// and seeds two clubs. The security tests attack it over HTTP, the way a holder of an API key would.
/// Everything of club B carries <see cref="Canary"/> in its texts: if that text ever shows up in an answer to a key of club A, data leaked.
/// </summary>
public sealed class ApiSecurityFixture : IAsyncLifetime
{
    public const string Canary = "ZZCANARYOFCLUBB";
    public const string Marker = "AAMARKEROFCLUBA";

    /// <summary>Part of <see cref="Canary"/> and <see cref="Marker"/>: what the sweeps search for, so a search has hits in both clubs.</summary>
    public const string SearchText = "OFCLUB";

    /// <summary>The name of <see cref="EnrolledMemberOfA"/>: it must never reach a member who is not active (ActiveMemberSecurityTests).</summary>
    public const string ActiveMemberName = "ZZACTIVEMEMBERNAME";
    public const string Password = "Sec-Test-1234!";

    /// <summary>The signing secret of the Stripe webhook in the app under test. The tests sign their own events with it.</summary>
    public const string StripeWebhookSecret = "whsec_security_test_secret";

    /// <summary>The signing secret of the billing webhook (events of the platform's own Stripe account).</summary>
    public const string BillingWebhookSecret = "whsec_billing_security_test_secret";
    public static readonly DateOnly ChildBirthday = new(2016, 5, 17);

    private string connectionString = null!;
    private string adminConnectionString = null!;
    private string databaseName = null!;
    private Factory factory = null!;
    private readonly Dictionary<int, string> cookies = [];

    public HttpClient Client { get; private set; } = null!;
    public TestServer Server => factory.Server;
    public IServiceProvider Services => factory.Services;

    public SeededClub ClubA { get; private set; } = null!;
    public SeededClub ClubB { get; private set; } = null!;

    /// <summary>
    /// A member of club A without any special role. Not enrolled in the active season, so not an active member: sees the calendar
    /// anonymized and can buy court time.
    /// </summary>
    public SeededUser MemberOfA { get; private set; } = null!;

    /// <summary>A member of club A without any special role who is enrolled in the active season: an active member.</summary>
    public SeededUser EnrolledMemberOfA { get; private set; } = null!;

    /// <summary>A club event of club A planned by <see cref="EnrolledMemberOfA"/>, who is also registered for it.</summary>
    public int EventOfEnrolledMemberOfA { get; private set; }

    /// <summary>
    /// An open play request of club A made by the admin of club A, asking <see cref="EnrolledMemberOfA"/> (active) and <see cref="TreasurerOfA"/> (active).
    /// Nobody else is part of it. Its comment is <c>Request for active {Marker}</c>.
    /// </summary>
    public int PlayRequestOfActiveInviteesId { get; private set; }

    /// <summary>Another member of club A without any special role, who has nothing to do with <see cref="MemberOfA"/>.</summary>
    public SeededUser OtherMemberOfA { get; private set; } = null!;

    /// <summary>A treasurer of club A who is no admin: looks after the membership fees, but must not connect the club with Stripe.</summary>
    public SeededUser TreasurerOfA { get; private set; } = null!;

    /// <summary>A sports director of club A (also a plain member, so the play mode allows them): may book for any member of the club, nothing else.</summary>
    public SeededUser SportsDirectorOfA { get; private set; } = null!;

    /// <summary>A sports director of club A without the role the play mode of the club allows: may not book at all.</summary>
    public SeededUser SportsDirectorWithoutModeRoleOfA { get; private set; } = null!;

    /// <summary>The clubhouse host ("Wirt") of club A: no other role, not enrolled. Keeps the tabs of the guests, nothing else.</summary>
    public SeededUser HostOfA { get; private set; } = null!;

    /// <summary>An auditor (Rechnungsprüfer) of club A, no other role: reads the accounting and records the audit, changes nothing else.</summary>
    public SeededUser AuditorOfA { get; private set; } = null!;

    /// <summary>The family of <see cref="MemberOfA"/> (the only parent) with one child that has no login of its own.</summary>
    public SeededFamily FamilyOfMemberOfA { get; private set; } = null!;

    /// <summary>The family of <see cref="OtherMemberOfA"/>, built the same way.</summary>
    public SeededFamily FamilyOfOtherMemberOfA { get; private set; } = null!;

    /// <summary>
    /// An admin of club A (user and member id of club A) who is also a plain member of club B and has a booking there.
    /// What this user does or sees in club B must not show up through club A.
    /// </summary>
    public SeededUser AdminOfAWhoPlaysInB { get; private set; } = null!;

    public async ValueTask InitializeAsync()
    {
        var configuration = TestConfigurationHelper.GetDefaultConfiguration(Directory.GetCurrentDirectory(), typeof(ApiSecurityFixture).Assembly);
        var templateConnectionString = configuration.GetConnectionString("Npgsql") ?? throw new PreconditionException("No connection string configured");

        // A copy of the migrated test database template (created by DatabaseAssemblyFixture), only for the app started here
        var template = new NpgsqlConnectionStringBuilder(templateConnectionString);
        databaseName = $"{template.Database}_security_{Guid.NewGuid():N}";
        adminConnectionString = new NpgsqlConnectionStringBuilder(templateConnectionString) { Database = "postgres", Pooling = false }.ConnectionString;
        connectionString = new NpgsqlConnectionStringBuilder(templateConnectionString) { Database = databaseName }.ConnectionString;

        await ExecuteAdmin($"""CREATE DATABASE "{databaseName}" TEMPLATE "{template.Database}" """);

        factory = new Factory(connectionString);
        Client = factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            AllowAutoRedirect = false,
            HandleCookies = false,
            BaseAddress = new Uri("https://localhost"),
        });

        await Seed();

        // Signing in is limited per client address and the sweeps also hit the sign-in endpoints, so the tests sign in once up front
        foreach (var user in new[] { ClubA.Admin, ClubB.Admin, ClubA.Member, ClubB.Member, MemberOfA, OtherMemberOfA, TreasurerOfA, SportsDirectorOfA, SportsDirectorWithoutModeRoleOfA, EnrolledMemberOfA, HostOfA, AuditorOfA })
            cookies[user.UserId] = await SignIn(user);
    }

    public async ValueTask DisposeAsync()
    {
        Client.Dispose();
        await factory.DisposeAsync();
        NpgsqlConnection.ClearAllPools();
        await ExecuteAdmin($"""DROP DATABASE IF EXISTS "{databaseName}" WITH (FORCE)""");
    }

    // ---------- database ----------

    /// <summary>A context without tenant filter and without user, for seeding and for looking at what the app did.</summary>
    public AppDbContext CreateDbContext()
        => new(new DbContextOptionsBuilder<AppDbContext>().UseNpgsql(connectionString).Options, null, null, null);

    public async Task<T> Db<T>(Func<AppDbContext, Task<T>> action)
    {
        await using var context = CreateDbContext();
        return await action(context);
    }

    public Task Db(Func<AppDbContext, Task> action) => Db(async context =>
    {
        await action(context);
        return 0;
    });

    public async Task<T> Scalar<T>(string sql, params NpgsqlParameter[] parameters)
    {
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand(sql, connection);
        command.Parameters.AddRange(parameters);
        return (T)(await command.ExecuteScalarAsync())!;
    }

    /// <summary>
    /// A fingerprint of everything a club owns: the content of every row with its <c>ClubId</c> (all tables that have one), the club itself
    /// and its users. API keys are left out because using a key updates its last use, the audit log because it records the attacks themselves.
    /// </summary>
    public async Task<string> Fingerprint(SeededClub club)
    {
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync();

        var tables = new List<string>();
        await using (var command = new NpgsqlCommand(
                         """SELECT table_name FROM information_schema.columns WHERE table_schema = 'public' AND column_name = 'ClubId' AND table_name NOT IN ('ClubApiKeys', 'AuditEvents') ORDER BY table_name""",
                         connection))
        await using (var reader = await command.ExecuteReaderAsync())
        {
            while (await reader.ReadAsync())
                tables.Add(reader.GetString(0));
        }

        tables.Count.Should().BeGreaterThan(10, "the fingerprint has to cover the tenant tables");

        var result = new StringBuilder();
        foreach (var table in tables)
            result.Append(table).Append('=').Append(await Hash($"""SELECT t::text AS row FROM "{table}" t WHERE "ClubId" = {club.Id}""")).Append(';');

        // The answers of the invitees and the players of the groups belong to the club through their parent
        result.Append("PlayRequestInvitees=").Append(await Hash(
            $"""SELECT t::text AS row FROM "PlayRequestInvitees" t WHERE t."PlayRequestId" IN (SELECT "Id" FROM "PlayRequests" WHERE "ClubId" = {club.Id})""")).Append(';');
        foreach (var (table, parent, key) in new[] { ("AccountingEntryLines", "AccountingEntries", "AccountingEntryId"), ("AccountingEntryChanges", "AccountingEntries", "AccountingEntryId"), ("FiscalYearOpeningBalances", "FiscalYears", "FiscalYearId") })
            result.Append(table).Append('=').Append(await Hash(
                $"""SELECT t::text AS row FROM "{table}" t WHERE t."{key}" IN (SELECT "Id" FROM "{parent}" WHERE "ClubId" = {club.Id})""")).Append(';');
        foreach (var table in new[] { "TeamMembers", "TeamPracticeWindows" })
            result.Append(table).Append('=').Append(await Hash(
                $"""SELECT t::text AS row FROM "{table}" t WHERE t."TeamId" IN (SELECT "Id" FROM "Teams" WHERE "ClubId" = {club.Id})""")).Append(';');
        result.Append("PlayerGroupMembers=").Append(await Hash(
            $"""SELECT t::text AS row FROM "PlayerGroupMembers" t WHERE t."PlayerGroupId" IN (SELECT "Id" FROM "PlayerGroups" WHERE "ClubId" = {club.Id})""")).Append(';');

        result.Append("Clubs=").Append(await Hash($"""SELECT t::text AS row FROM "Clubs" t WHERE "Id" = {club.Id}""")).Append(';');
        result.Append("Users=").Append(await Hash($"""SELECT t::text AS row FROM "AspNetUsers" t WHERE "Id" IN ({string.Join(',', club.UserIds)})""")).Append(';');
        return result.ToString();

        async Task<string> Hash(string rows)
        {
            await using var command = new NpgsqlCommand($"SELECT coalesce(md5(string_agg(row, '|' ORDER BY row)), 'empty') || ':' || count(*) FROM ({rows}) x", connection);
            return (string)(await command.ExecuteScalarAsync())!;
        }
    }

    private async Task ExecuteAdmin(string sql)
    {
        await using var connection = new NpgsqlConnection(adminConnectionString);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand(sql, connection);
        await command.ExecuteNonQueryAsync();
    }

    // ---------- keys ----------

    /// <summary>Stores a new key directly (not limited to 20 keys per club like the app is) and returns the key.</summary>
    public async Task<SeededKey> NewKey(SeededClub club, int? userId = null, bool isReadOnly = false, DateTimeOffset? expiresAt = null)
    {
        var (key, token) = ClubApiKey.Create(club.Id, userId ?? club.Admin.UserId, $"Security test {Guid.NewGuid():N}", isReadOnly, expiresAt);
        await Db(async context =>
        {
            context.ClubApiKeys.Add(key);
            await context.SaveChangesAsync();
        });
        return new SeededKey(key.Id, token, club.Id, key.CreatedByUserId);
    }

    /// <summary>A new club with the usual resources; <paramref name="sharesPlayers"/> makes it an ATP club.</summary>
    public Task<SeededClub> NewClub(string text, bool sharesPlayers)
        => Db(context => AddClub(context, text, administrator: false, sharesPlayers));

    /// <summary>A new admin of the club, for tests that take the admin role away again.</summary>
    public Task<SeededUser> NewAdmin(SeededClub club)
        => Db(context => AddUser(context, club, $"temp-admin-{Guid.NewGuid():N}", "Temp", [MemberRole.User, MemberRole.Admin]));

    // ---------- requests ----------

    public async Task<ApiResponse> Send(HttpMethod method, string url, string? authorization = null, string? body = null, Action<HttpRequestMessage>? configure = null)
    {
        using var request = new HttpRequestMessage(method, url);
        if (authorization is not null)
            request.Headers.TryAddWithoutValidation("Authorization", authorization);
        if (body is not null)
            request.Content = new StringContent(body, Encoding.UTF8, "application/json");
        configure?.Invoke(request);

        using var response = await Client.SendAsync(request);
        return await ApiResponse.From(response);
    }

    /// <summary>Calls an endpoint with an empty JSON body, or with a small file where the endpoint takes an upload.</summary>
    public Task<ApiResponse> Send(ApiEndpoint endpoint, string url, SeededKey? key)
        => Send(new HttpMethod(endpoint.Method), url, key?.Bearer, endpoint.HasBody && !endpoint.TakesUpload ? "{}" : null, request =>
        {
            if (!endpoint.TakesUpload)
                return;

            var file = new ByteArrayContent([0x89, 0x50, 0x4E, 0x47]);
            file.Headers.ContentType = new MediaTypeHeaderValue("image/png");
            request.Content = new MultipartFormDataContent { { file, "file", "attack.png" } };
        });

    /// <summary>The cookie header of a user who signed in with email and password like in the app.</summary>
    public Task<string> Login(SeededUser user) => Task.FromResult(cookies[user.UserId]);

    /// <summary>A new sign-in (a session of its own) of a user the test created, e.g. a second device.</summary>
    public Task<string> SignInAgain(SeededUser user) => SignIn(user);

    private async Task<string> SignIn(SeededUser user)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/Account/Login");
        // Every seeded user signs in from an address of their own, so the sign-in limit per address (10 a minute) does not grow with the number of users
        request.Headers.Add("X-Forwarded-For", $"10.77.{user.UserId / 250 % 250}.{user.UserId % 250 + 1}");
        request.Content = new StringContent($$"""{"email":"{{user.Email}}","password":"{{Password}}","rememberMe":false}""", Encoding.UTF8, "application/json");
        using var response = await Client.SendAsync(request);
        response.StatusCode.Should().Be(HttpStatusCode.OK, "the seeded user must be able to sign in");

        var cookies = response.Headers.GetValues("Set-Cookie").Select(cookie => cookie.Split(';')[0]);
        return string.Join("; ", cookies);
    }

    // ---------- seed ----------

    private async Task Seed()
    {
        await using var context = CreateDbContext();

        ClubA = await AddClub(context, Marker, administrator: true);
        ClubB = await AddClub(context, Canary, administrator: false);
        MemberOfA = await AddUser(context, ClubA, "member-a", Marker, [MemberRole.User]);
        OtherMemberOfA = await AddUser(context, ClubA, "other-member-a", Marker, [MemberRole.User]);
        EnrolledMemberOfA = await AddUser(context, ClubA, "enrolled-member-a", ActiveMemberName, [MemberRole.User]);
        context.Add(new MemberSeason(EnrolledMemberOfA.MemberId, ClubA.SeasonId));
        // ...and in the team of club A, so the sweeps of an active member reach its roster and practice (names only)
        var teamOfA = await context.Teams.Include(t => t.Members).SingleAsync(t => t.Id == ClubA.TeamId);
        teamOfA.AddMembers([EnrolledMemberOfA.MemberId]);

        // A booking of the active member with a comment: shown in full to active members only
        var activeStart = new DateTimeOffset(DateOnly.FromDateTime(DateTime.UtcNow).AddDays(3).ToDateTime(new TimeOnly(12, 0)), TimeSpan.Zero);
        context.Add(new Booking(ClubA.Id, ClubA.CourtId, ClubA.PlayModeId, new DateTimeOffsetInterval(activeStart, activeStart.AddHours(1)), TimeZoneInfo.Utc.Id,
            [EnrolledMemberOfA.MemberId, ClubA.Admin.MemberId], $"Comment {ActiveMemberName}"));
        await context.SaveChangesAsync();

        // An event the active member planned and registered for: their name is in CreatedByName and in the registrations
        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        var activeEvent = new ClubEvent(ClubA.Id, EnrolledMemberOfA.MemberId, new ClubEvent.EventData(
            "Event of the active member", null, null, ClubEventCategory.Social, today.AddDays(8), null, null, null, true, null, null, [], NotifyMembers: false));
        activeEvent.Register(EnrolledMemberOfA.MemberId, 1, [], "Comment of the active member", DateTimeOffset.UtcNow);
        context.Add(activeEvent);
        await context.SaveChangesAsync();
        EventOfEnrolledMemberOfA = activeEvent.Id;
        TreasurerOfA = await AddUser(context, ClubA, "treasurer-a", Marker, [MemberRole.User, MemberRole.Treasurer]);
        SportsDirectorOfA = await AddUser(context, ClubA, "sports-director-a", Marker, [MemberRole.User, MemberRole.SportsDirector]);
        SportsDirectorWithoutModeRoleOfA = await AddUser(context, ClubA, "sports-director-no-mode-a", Marker, [MemberRole.SportsDirector]);

        var activeRequestStart = new DateTimeOffset(DateOnly.FromDateTime(DateTime.UtcNow).AddDays(11).ToDateTime(new TimeOnly(16, 0)), TimeSpan.Zero);
        var requestOfActiveInvitees = PlayRequest.Create(ClubA.Id, ClubA.Admin.MemberId, new PlayRequest.RequestData(
            ClubA.PlayModeId, new DateTimeOffsetInterval(activeRequestStart, activeRequestStart.AddHours(1)), TimeZoneInfo.Utc.Id, [ClubA.CourtId], 3,
            [EnrolledMemberOfA.MemberId, TreasurerOfA.MemberId], $"Request for active {Marker}", null), DateTimeOffset.UtcNow);
        context.Add(requestOfActiveInvitees);
        await context.SaveChangesAsync();
        PlayRequestOfActiveInviteesId = requestOfActiveInvitees.Id;

        HostOfA = await AddUser(context, ClubA, "host-a", Marker, [MemberRole.User, MemberRole.ClubhouseHost]);
        AuditorOfA = await AddUser(context, ClubA, "auditor-a", Marker, [MemberRole.User, MemberRole.Auditor]);
        FamilyOfMemberOfA = await AddFamily(context, ClubA, MemberOfA, "Ownchild");
        FamilyOfOtherMemberOfA = await AddFamily(context, ClubA, OtherMemberOfA, "Otherchild");

        AdminOfAWhoPlaysInB = await AddUser(context, ClubA, "admin-in-both", Marker, [MemberRole.User, MemberRole.Admin]);
        var memberInB = new ClubMember(AdminOfAWhoPlaysInB.UserId, ClubB.Id, [MemberRole.User]);
        context.Add(memberInB);
        await context.SaveChangesAsync();

        var start = new DateTimeOffset(DateOnly.FromDateTime(DateTime.UtcNow).AddDays(6).ToDateTime(new TimeOnly(11, 0)), TimeSpan.Zero);
        context.Add(new Booking(ClubB.Id, ClubB.CourtId, ClubB.PlayModeId, new DateTimeOffsetInterval(start, start.AddHours(1)), TimeZoneInfo.Utc.Id, [memberInB.Id, ClubB.Member.MemberId], $"Comment {Canary}"));
        await context.SaveChangesAsync();
    }

    private static async Task<SeededClub> AddClub(AppDbContext context, string text, bool administrator, bool sharesPlayers = false)
    {
        var club = new Club(
            $"Club {text}",
            new TimeOnlyInterval(new TimeOnly(7, 0), new TimeOnly(22, 0)),
            new TimeOnlyInterval(new TimeOnly(18, 0), new TimeOnly(20, 0)),
            [new Club.PlayModeDto([MemberRole.User], System.Drawing.Color.Brown, 2, true, $"Single {text}", TimeSpan.FromHours(1), false, true)]);
        club.SetIsAtpClub(sharesPlayers);
        context.Add(club);
        context.Add(new ClubLogo(club.Id, Encoding.UTF8.GetBytes($"logo {text}"), "image/png", DateTimeOffset.UtcNow));
        await context.SaveChangesAsync();

        var seeded = new SeededClub { Id = club.Id, PlayModeId = club.PlayModes[0].Id };

        // The admin of club A is also an administrator of the whole installation: the strongest account a key can be created by
        seeded.Admin = await AddUser(context, seeded, $"admin-{text}", text, [MemberRole.User, MemberRole.Admin], administrator);
        seeded.Member = await AddUser(context, seeded, $"player-{text}", text, [MemberRole.User]);

        var court = new Court(club.Id, $"Court {text}", "C1");
        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        var season = new Season(club.Id, new DateOnlyInterval(today.AddDays(-30), today.AddDays(300)));
        context.AddRange(court, season);
        await context.SaveChangesAsync();
        seeded.CourtId = court.Id;
        seeded.SeasonId = season.Id;

        var start = new DateTimeOffset(today.AddDays(5).ToDateTime(new TimeOnly(10, 0)), TimeSpan.Zero);
        var booking = new Booking(club.Id, court.Id, seeded.PlayModeId, new DateTimeOffsetInterval(start, start.AddHours(1)), TimeZoneInfo.Utc.Id, [seeded.Admin.MemberId, seeded.Member.MemberId], $"Comment {text}");
        var clubEvent = new ClubEvent(club.Id, seeded.Admin.MemberId, new ClubEvent.EventData(
            $"Event {text}", $"Description {text}", $"Location {text}", ClubEventCategory.Social, today.AddDays(7), null, null, null, false, null, null, [], NotifyMembers: false));
        var announcement = new ClubAnnouncement(club.Id, seeded.Admin.MemberId, new ClubAnnouncement.AnnouncementData($"News {text}", $"Body {text}", false, null), DateTimeOffset.UtcNow);
        var blocking = new CourtBlocking(club.Id, new CourtBlocking.BlockingData(
            $"Blocking {text}", [court.Id], today.AddDays(9), today.AddDays(9), new TimeOnly(10, 0), new TimeOnly(14, 0), TimeZoneInfo.Utc.Id, null, null));
        context.AddRange(booking, clubEvent, announcement, blocking);
        await context.SaveChangesAsync();

        // The basis and every module, so the endpoints of the modules answer; and what the club pays the platform (its billing contact is a person)
        foreach (var module in ClubModules.Grantable)
            context.Add(new ClubModuleGrant(club.Id, module, ModuleGrantSource.Granted, today.AddDays(-1), null, $"Grant {text}", null));
        var priceList = await context.BillingPriceLists.OrderBy(p => p.ValidFrom).FirstAsync();
        var subscription = new ClubSubscription(club.Id, priceList, today.Year, [ClubModule.Statistics],
            BillingContact.Create($"Billing {text}", $"billing-{text.ToLowerInvariant()}@example.test", $"Street {text}", "6800", "Feldkirch", "AT", null), 0, 0);
        // Billed for this year: the renewal job runs in this app every ten minutes and would bill it in the middle of a test
        subscription.MarkBilled(today.Year, 1, 3);
        context.Add(subscription);
        await context.SaveChangesAsync();
        seeded.SubscriptionId = subscription.Id;

        seeded.BookingId = booking.Id;
        seeded.ClubEventId = clubEvent.Id;
        seeded.ClubAnnouncementId = announcement.Id;
        seeded.CourtBlockingId = blocking.Id;

        // A plan and a paid order of the plain member, with the text of the club in everything a list could show
        var plan = new MembershipPlan(club.Id, season.Id, new MembershipPlan.PlanData(
            $"Plan {text}", $"Description {text}", 12000, 1, false, null, null, false, false, false, true, null, null, true), 1);
        context.Add(plan);
        await context.SaveChangesAsync();

        var order = new MembershipOrder(plan, seeded.Member.MemberId, [seeded.Member.MemberId], $"Note {text}");
        order.MarkPaid(MembershipPaymentMethod.Cash, DateTimeOffset.UtcNow, seeded.Admin.MemberId);
        context.Add(order);
        await context.SaveChangesAsync();

        seeded.PlanId = plan.Id;
        seeded.OrderId = order.Id;

        // Court sales: settings with a play mode for bought slots, a price rule, a paid purchase of the plain member and a credit
        club = await context.Clubs.Include(c => c.PlayModes).SingleAsync(c => c.Id == club.Id);
        club.AddPlayMode(new Club.PlayModeDto([MemberRole.User], System.Drawing.Color.Gray, null, false, $"Bought {text}", null, false, false));
        await context.SaveChangesAsync();
        var boughtPlayModeId = club.PlayModes.Single(p => p.Name == $"Bought {text}").Id;

        var settings = new CourtSaleSettings(club.Id);
        settings.Update(new CourtSaleSettings.SettingsData(true, boughtPlayModeId, "Europe/Vienna", 120, 14, 3));
        var rule = new CourtPriceRule(club.Id, new CourtPriceRule.RuleData([], Enum.GetValues<DayOfWeek>(), TimeOnly.MinValue, TimeOnly.MinValue, 2000, $"Rule {text}"));
        var boughtStart = new DateTimeOffset(today.AddDays(4).ToDateTime(new TimeOnly(15, 0)), TimeSpan.Zero);
        var boughtSlot = new DateTimeOffsetInterval(boughtStart, boughtStart.AddHours(1));
        var boughtBooking = new Booking(club.Id, court.Id, boughtPlayModeId, boughtSlot, "Europe/Vienna", [seeded.Member.MemberId]);
        context.AddRange(settings, rule, boughtBooking);
        await context.SaveChangesAsync();

        var purchase = new CourtPurchase(club.Id, seeded.Member.MemberId, court.Id, boughtBooking.Id, boughtSlot, new CourtQuote(2000, "eur", []), false, 2000);
        purchase.StartCheckout($"cs_{text}", DateTimeOffset.UtcNow.AddMinutes(30));
        purchase.MarkPaid(DateTimeOffset.UtcNow, $"pi_{text}");
        var grant = new BookingCreditGrant(club.Id, seeded.Member.MemberId, 2, BookingCreditReason.GrantedByClub, $"Note {text}", seeded.Admin.MemberId);
        context.AddRange(purchase, grant);
        await context.SaveChangesAsync();

        seeded.CourtPurchaseId = purchase.Id;
        seeded.PriceRuleId = rule.Id;
        seeded.BoughtBookingId = boughtBooking.Id;

        // Clubhouse: an item on the menu and an open tab of the plain member with it, and a tab of a guest from outside
        var item = new ClubhouseItem(club.Id, new ClubhouseItem.ItemData($"Beer {text}", ClubhouseItemCategory.Drink, 450, true, 0));
        context.Add(item);
        await context.SaveChangesAsync();

        // The host's SumUp account (the "tokens" are only text, SumUp is not configured here) and a tab the member paid in the app.
        // It comes first: while it is locked for its payment it must be the only unpaid tab of the member.
        var now = DateTimeOffset.UtcNow;
        context.Add(new ClubhouseSumUpAccount(club.Id, $"M{club.Id}", $"Bar {text}", seeded.Admin.MemberId,
            new ClubhouseSumUpAccount.EncryptedTokens($"access {text}", now.AddHours(1), $"refresh {text}"), now));
        var paidTab = new ClubhouseTab(club.Id, seeded.Member.MemberId, null, seeded.Admin.MemberId, now.AddDays(-1));
        paidTab.Add(item, 1, seeded.Admin.MemberId, now.AddDays(-1));
        paidTab.StartOnlinePayment();
        context.Add(paidTab);
        await context.SaveChangesAsync();

        var payment = new ClubhouseTabPayment(paidTab, seeded.Member.MemberId, $"M{club.Id}", now.AddDays(-1));
        payment.AttachCheckout($"chk_{club.Id}", $"https://checkout.sumup.test/{club.Id}");
        payment.MarkPaid($"TX{club.Id}", now.AddDays(-1));
        paidTab.MarkPaidOnline(now.AddDays(-1));
        context.Add(payment);
        await context.SaveChangesAsync();

        var tab = new ClubhouseTab(club.Id, seeded.Member.MemberId, null, seeded.Admin.MemberId, DateTimeOffset.UtcNow);
        var line = tab.Add(item, 2, seeded.Admin.MemberId, DateTimeOffset.UtcNow);
        var walkIn = new ClubhouseTab(club.Id, null, $"Guest {text}", seeded.Admin.MemberId, DateTimeOffset.UtcNow);
        walkIn.Add(item, 1, seeded.Admin.MemberId, DateTimeOffset.UtcNow);
        context.AddRange(tab, walkIn);
        await context.SaveChangesAsync();

        seeded.ClubhouseItemId = item.Id;
        seeded.ClubhouseTabId = tab.Id;
        seeded.ClubhouseTabLineId = line.Id;

        seeded.ClubhouseTabPaymentId = payment.Id;
        seeded.ClubhousePaidTabId = paidTab.Id;

        // Play requests: an open request of the admin to the plain member, and the admin's group with that member
        var requestStart = new DateTimeOffset(today.AddDays(10).ToDateTime(new TimeOnly(16, 0)), TimeSpan.Zero);
        var playRequest = PlayRequest.Create(club.Id, seeded.Admin.MemberId, new PlayRequest.RequestData(
            seeded.PlayModeId, new DateTimeOffsetInterval(requestStart, requestStart.AddHours(1)), TimeZoneInfo.Utc.Id, [court.Id], 2,
            [seeded.Member.MemberId], $"Request {text}", null), DateTimeOffset.UtcNow);
        var playerGroup = new PlayerGroup(club.Id, seeded.Admin.MemberId, $"Group {text}", [seeded.Member.MemberId]);
        context.AddRange(playRequest, playerGroup);
        await context.SaveChangesAsync();

        seeded.PlayRequestId = playRequest.Id;
        seeded.PlayerGroupId = playerGroup.Id;

        // Teams: a team of the season with the admin as captain and the plain member, and practice time on the court
        var team = new Team(club.Id, season.Id, $"Team {text}", Sport.Tennis, false, 0);
        team.AddMembers([seeded.Admin.MemberId, seeded.Member.MemberId]);
        team.SetCaptain(seeded.Admin.MemberId);
        team.SetPracticeWindows([new PracticeWindowData(today, today.AddDays(60), 120, seeded.PlayModeId, false, [court.Id])], season.Period.From, season.Period.To);
        context.Add(team);
        await context.SaveChangesAsync();
        seeded.TeamId = team.Id;

        // Permissions: an extra permission taken from the plain member (nothing the other tests rely on)
        var permissionGrant = new Bookennis.Domain.Permissions.PermissionGrant(club.Id, seeded.Member.MemberId, Bookennis.Domain.Permissions.Permission.OneTimeBadgesManage,
            null, null, Bookennis.Domain.Permissions.PermissionEffect.Deny, seeded.Admin.MemberId, $"Grant {text}");
        context.Add(permissionGrant);
        await context.SaveChangesAsync();
        seeded.PermissionGrantId = permissionGrant.Id;

        // Accounting: the books of the club with a bank account, a category, a cost center, an entry of the plain member with a
        // receipt, and a receipt in the inbox, all with the text of the club
        var fiscalYear = FiscalYear.First(club.Id, 1, today.Year, today);
        var moneyAccount = new MoneyAccount(club.Id, new MoneyAccount.AccountData($"Bank {text}", MoneyAccountKind.Bank, "AT611904300234573201", 0));
        var category = new AccountingCategory(club.Id, new AccountingCategory.CategoryData(AccountingCategoryKind.Income, "4000", $"Fees {text}", TaxSphere.NonProfit));
        var costCenter = new CostCenter(club.Id, $"Youth {text}");
        context.AddRange(new AccountingSettings(club.Id, 1), fiscalYear, moneyAccount, category, costCenter);
        await context.SaveChangesAsync();
        fiscalYear.SetOpeningBalance(moneyAccount.Id, 10_000);

        var receipt = new AccountingReceipt(club.Id, $"receipt-{text}.pdf", Encoding.UTF8.GetBytes($"%PDF-1.7 {text}"), seeded.Admin.MemberId, now);
        var inboxReceipt = new AccountingReceipt(club.Id, $"inbox-{text}.pdf", Encoding.UTF8.GetBytes($"%PDF-1.7 inbox {text}"), seeded.Admin.MemberId, now);
        var entry = new AccountingEntry(fiscalYear, new AccountingEntry.EntryData(today, $"Entry {text}", AccountingEntryKind.Booking, moneyAccount.Id, null, null,
            [new AccountingEntry.LineData(category.Id, costCenter.Id, 12_000)], seeded.Member.MemberId, $"Payer {text}"), [], seeded.Admin.MemberId, now);
        context.AddRange(receipt, inboxReceipt, entry);
        await context.SaveChangesAsync();
        receipt.AttachTo(entry);
        await context.SaveChangesAsync();

        seeded.FiscalYearId = fiscalYear.Id;
        seeded.MoneyAccountId = moneyAccount.Id;
        seeded.AccountingCategoryId = category.Id;
        seeded.CostCenterId = costCenter.Id;
        seeded.AccountingEntryId = entry.Id;
        seeded.AccountingReceiptId = receipt.Id;
        seeded.AccountingInboxReceiptId = inboxReceipt.Id;

        // Automatic entries and the bank: an open suggestion, an imported bank line and a rule, with the text of the club
        var proposal = new AccountingProposal(club.Id, AccountingSource.MembershipFees, $"security:{club.Id}",
            new AccountingProposal.ProposalData(today, $"Proposal {text}", AccountingEntryKind.Booking, moneyAccount.Id, null, category.Id, 5_000, seeded.Member.MemberId, $"Payer {text}"), now);
        var statementLine = new BankStatementLine(today, null, 4_200, $"Sender {text}", null, $"Reference {text}", null);
        var import = new BankStatementImport(club.Id, moneyAccount.Id, $"statement-{text}.xml", BankStatementFormat.Camt053,
            new BankStatement(null, null, 14_200, today, [statementLine]), 1, 0, seeded.Admin.MemberId, now);
        var bankRule = new BankRule(club.Id, new BankRule.RuleData($"Rule {text}", null, BankRuleDirection.Any, category.Id, costCenter.Id, null, null));
        context.AddRange(proposal, import, bankRule);
        await context.SaveChangesAsync();
        var bankLine = new BankTransaction(club.Id, moneyAccount.Id, import.Id, statementLine, BankTransaction.FingerprintOf(statementLine, 0));
        context.Add(bankLine);
        await context.SaveChangesAsync();

        // Invoices: the club's details and an issued invoice to the plain member
        var invoiceSettings = new InvoiceSettings(club.Id, new InvoiceSettings.SettingsData($"Street {text}", null, null, moneyAccount.Id, null, "RE", 14, null));
        var invoice = new Invoice(club.Id, new Invoice.InvoiceData(seeded.Member.MemberId, $"Recipient {text}", $"Address {text}", "invoice@security.test", $"Invoice {text}", null, null,
            today, today.AddDays(14), [new Invoice.LineData($"Line {text}", 1, 9_000, category.Id, null)]), german: true);
        invoice.Issue(invoiceSettings, 1, now);
        context.AddRange(invoiceSettings, invoice);
        await context.SaveChangesAsync();
        seeded.InvoiceId = invoice.Id;

        // A receipt of the plain member for the treasurer (with the IBAN and the file), the budget, and a donation certificate
        var claim = new ExpenseClaim(club.Id, seeded.Member.MemberId, $"Sender {text}", new ExpenseClaim.ClaimData($"Claim {text}", 2_450, today, ExpensePaidBy.Member, "DE89370400440532013000"), now);
        var donationSettings = new DonationSettings(club.Id, new DonationSettings.SettingsData($"Street {text}", $"Town {text}", "Office", "1/2/3", DonationNoticeKind.Exemption, today.AddDays(-5), "2024", "des Sports", false));
        var certificate = new DonationCertificate(club.Id, today.Year, 1,
            new DonationCertificate.CertificateData(entry.Id, null, $"Donor {text}", $"Donor street {text}", 100, today, false), seeded.Admin.MemberId, now);
        certificate.SetPdf(Encoding.UTF8.GetBytes($"%PDF-1.7 certificate {text}"));
        context.AddRange(claim, donationSettings, certificate, new BudgetLine(fiscalYear, category.Id, costCenter.Id, 7_000));
        await context.SaveChangesAsync();
        var claimFile = new AccountingReceipt(club.Id, $"claim-{text}.pdf", Encoding.UTF8.GetBytes($"%PDF-1.7 claim {text}"), seeded.Member.MemberId, now);
        claimFile.BelongTo(claim);
        context.Add(claimFile);
        await context.SaveChangesAsync();
        seeded.ExpenseClaimId = claim.Id;
        seeded.ExpenseClaimFileId = claimFile.Id;
        seeded.DonationCertificateId = certificate.Id;

        seeded.AccountingProposalId = proposal.Id;
        seeded.BankTransactionId = bankLine.Id;
        seeded.BankRuleId = bankRule.Id;

        // Resources the sweeps otherwise only reached with a made-up id: a family of a parent of its own with a child (the other tests
        // count the families of admin and member), the badges of the season, a subscription plan of the admin and a team of the plain
        // member, all with the text of the club
        var parent = await AddUser(context, seeded, "parent", text, [MemberRole.User]);
        var kid = new User($"Kid{text}", $"Last{text}", ChildBirthday, Gender.Female, parent.UserId);
        context.Add(kid);
        await context.SaveChangesAsync();
        var kidMember = new ClubMember(kid.Id, club.Id, [MemberRole.User]);
        context.Add(kidMember);
        await context.SaveChangesAsync();
        seeded.UserIds.Add(kid.Id);

        var clubFamily = new Family(club.Id, [parent.MemberId], [kidMember.Id]);
        var oneTimeBadge = new OneTimeBadge(club.Id, season.Id, $"Badge {text}", $"Description {text}");
        var badgeTier = new BadgeTier(club.Id, season.Id, 1, $"Tier {text}", $"Description {text}", 1, 0);
        var subscriptionPlan = new Bookennis.Domain.SubscriptionPlans.SubscriptionPlan(club.Id, seeded.Admin.UserId, $"Plan {text}", today, today.AddDays(90), 2);
        context.AddRange(clubFamily, oneTimeBadge, badgeTier, subscriptionPlan);
        await context.SaveChangesAsync();

        seeded.FamilyId = clubFamily.Id;
        seeded.OneTimeBadgeId = oneTimeBadge.Id;
        seeded.BadgeTierId = badgeTier.Id;
        seeded.SubscriptionPlanId = subscriptionPlan.Id;
        return seeded;
    }

    private static async Task<SeededFamily> AddFamily(AppDbContext context, SeededClub club, SeededUser parent, string childFirstName)
    {
        var child = new User(childFirstName, $"Last{Marker}", ChildBirthday, Gender.Male, parent.UserId);
        context.Add(child);
        await context.SaveChangesAsync();

        var childMember = new ClubMember(child.Id, club.Id, [MemberRole.User]);
        context.Add(childMember);
        await context.SaveChangesAsync();

        var family = new Family(club.Id, [parent.MemberId], [childMember.Id]);
        context.Add(family);
        await context.SaveChangesAsync();

        club.UserIds.Add(child.Id);
        return new SeededFamily(family.Id, parent.MemberId, childMember.Id, child.Id);
    }

    private static async Task<SeededUser> AddUser(AppDbContext context, SeededClub club, string name, string text, MemberRole[] roles, bool administrator = false)
    {
        var email = $"{name}-{club.Id}@security.test".ToLowerInvariant();
        var user = new User(email, email, $"First{text}", $"Last{text}", new DateOnly(1990, 1, 1), Gender.Female, $"Street {text}", $"City {text}", "1010")
        {
            NormalizedEmail = email.ToUpperInvariant(),
            NormalizedUserName = email.ToUpperInvariant(),
            EmailConfirmed = true,
            SecurityStamp = Guid.NewGuid().ToString("N"),
        };
        user.PasswordHash = new PasswordHasher<User>().HashPassword(user, Password);
        context.Add(user);
        await context.SaveChangesAsync();

        context.Add(new IdentityUserRole<int> { UserId = user.Id, RoleId = (int)UserRoles.User });
        if (administrator)
            context.Add(new IdentityUserRole<int> { UserId = user.Id, RoleId = (int)UserRoles.Administrator });

        var member = new ClubMember(user.Id, club.Id, roles);
        context.Add(member);
        await context.SaveChangesAsync();

        club.UserIds.Add(user.Id);
        return new SeededUser(user.Id, member.Id, email);
    }

    // ---------- host ----------

    private sealed class Factory(string connectionString) : WebApplicationFactory<Program>
    {
        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            // Production: what is only switched on for development (Swagger UI, the document with all endpoints) must not be reachable
            builder.UseEnvironment("Production");
            builder.UseSetting("ConnectionString", connectionString);
            builder.UseSetting("AppUrl", "https://localhost");
            builder.UseSetting("Email:SenderAddress", "noreply@security.test");
            builder.UseSetting("Email:SenderName", "Security tests");
            builder.UseSetting("Email:SmtpServer", "localhost");
            builder.UseSetting("Email:SmtpPort", "1");

            // Keys that exist nowhere: online payment is switched on, so the webhook checks signatures, but nothing can reach Stripe
            builder.UseSetting("Stripe:SecretKey", "sk_test_security_tests_only");
            builder.UseSetting("Stripe:WebhookSecret", StripeWebhookSecret);
            builder.UseSetting("Billing:WebhookSecret", BillingWebhookSecret);

            // The sweeps set club locations: no weather is fetched from MET Norway
            builder.UseSetting("Weather:IsEnabled", "false");

            builder.ConfigureTestServices(services =>
            {
                services.AddTransient<IStartupFilter, ProbeStartupFilter>();

                // The security stamp is checked on every request (30 minutes in the app), so every test also runs through the check
                services.Configure<SecurityStampValidatorOptions>(options => options.ValidationInterval = TimeSpan.Zero);
            });
        }
    }

    /// <summary>
    /// Reports with every response who the request ran as, after the whole pipeline has decided it. This lets the tests check the
    /// identity itself and not only infer it from status codes.
    /// </summary>
    private sealed class ProbeStartupFilter : IStartupFilter
    {
        public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next) => app =>
        {
            app.Use(async (context, nextMiddleware) =>
            {
                context.Response.OnStarting(() =>
                {
                    var user = context.User;
                    context.Response.Headers[ApiResponse.KeyHeader] = user.GetClubApiKeyId() ?? "";
                    context.Response.Headers[ApiResponse.UserHeader] = user.FindFirst(JwtRegisteredClaimNames.Sub)?.Value ?? "";
                    context.Response.Headers[ApiResponse.RolesHeader] = string.Join(',', user.Claims.Where(c => c.Type == System.Security.Claims.ClaimTypes.Role).Select(c => c.Value));
                    return Task.CompletedTask;
                });

                // Like the web server: an error nobody handled is answered with 500 (the test server would throw it at the test instead)
                try
                {
                    await nextMiddleware();
                }
                catch (Exception) when (!context.Response.HasStarted)
                {
                    context.Response.Clear();
                    context.Response.StatusCode = StatusCodes.Status500InternalServerError;
                }
            });
            next(app);
        };
    }
}

public sealed class SeededClub
{
    public int Id { get; init; }
    public int PlayModeId { get; init; }
    public SeededUser Admin { get; set; } = null!;
    public SeededUser Member { get; set; } = null!;
    public int CourtId { get; set; }
    public int SeasonId { get; set; }
    public int SubscriptionId { get; set; }
    public int BookingId { get; set; }
    public int ClubEventId { get; set; }
    public int ClubAnnouncementId { get; set; }
    public int CourtBlockingId { get; set; }
    public int PlanId { get; set; }
    public int OrderId { get; set; }
    public int CourtPurchaseId { get; set; }
    public int PriceRuleId { get; set; }
    public int BoughtBookingId { get; set; }
    public int ClubhouseItemId { get; set; }
    public int ClubhouseTabId { get; set; }
    public int PermissionGrantId { get; set; }
    public int ClubhouseTabLineId { get; set; }
    public int ClubhouseTabPaymentId { get; set; }

    /// <summary>An open play request of <see cref="Admin"/> that asks <see cref="Member"/> (who is not an active member). Comment <c>Request {text}</c>.</summary>
    public int PlayRequestId { get; set; }

    /// <summary>A group of <see cref="Admin"/> with <see cref="Member"/> in it, named <c>Group {text}</c>.</summary>
    public int PlayerGroupId { get; set; }

    /// <summary>A team of the season named <c>Team {text}</c>: <see cref="Admin"/> (captain) and <see cref="Member"/>, with practice time on the court.</summary>
    public int TeamId { get; set; }

    /// <summary>A tab of <see cref="Member"/> paid in the app with <see cref="ClubhouseTabPaymentId"/> (checkout <c>chk_{Id}</c>).</summary>
    public int ClubhousePaidTabId { get; set; }

    /// <summary>The open fiscal year of this calendar year, with an opening balance of the bank account.</summary>
    public int FiscalYearId { get; set; }

    /// <summary>The bank account <c>Bank {text}</c>.</summary>
    public int MoneyAccountId { get; set; }

    public int AccountingCategoryId { get; set; }
    public int CostCenterId { get; set; }

    /// <summary>An income entry <c>Entry {text}</c> paid by <see cref="Member"/>, with <see cref="AccountingReceiptId"/>.</summary>
    public int AccountingEntryId { get; set; }

    public int AccountingReceiptId { get; set; }

    /// <summary>A receipt in the inbox (no entry): the only one that can be deleted.</summary>
    public int AccountingInboxReceiptId { get; set; }

    /// <summary>An open suggestion <c>Proposal {text}</c> (membership fee of <see cref="Member"/>).</summary>
    public int AccountingProposalId { get; set; }

    /// <summary>An open bank line <c>Reference {text}</c> of the bank account.</summary>
    public int BankTransactionId { get; set; }

    /// <summary>A bank rule looking for <c>Rule {text}</c>.</summary>
    public int BankRuleId { get; set; }

    /// <summary>An issued invoice <c>Invoice {text}</c> to <see cref="Member"/>.</summary>
    public int InvoiceId { get; set; }

    /// <summary>An open receipt <c>Claim {text}</c> that <see cref="Member"/> sent to the treasurer, with <see cref="ExpenseClaimFileId"/>.</summary>
    public int ExpenseClaimId { get; set; }

    public int ExpenseClaimFileId { get; set; }

    /// <summary>A certificate for <c>Donor {text}</c>.</summary>
    public int DonationCertificateId { get; set; }

    /// <summary>A family of a parent of its own (<c>parent-…</c>) with a child (<c>Kid{text}</c>).</summary>
    public int FamilyId { get; set; }

    public int OneTimeBadgeId { get; set; }
    public int BadgeTierId { get; set; }

    /// <summary>A subscription plan of <see cref="Admin"/> named <c>Plan {text}</c>.</summary>
    public int SubscriptionPlanId { get; set; }

    public List<int> UserIds { get; } = [];
}

public sealed record SeededUser(int UserId, int MemberId, string Email);

public sealed record SeededFamily(int Id, int ParentMemberId, int ChildMemberId, int ChildUserId);

public sealed record SeededKey(int Id, string Token, int ClubId, int UserId)
{
    public string Bearer => $"Bearer {Token}";
}

/// <summary>An answer of the app together with what the probe reported about the identity of the request.</summary>
public sealed record ApiResponse(HttpStatusCode Status, string Body, string? KeyId, string? UserId, string Roles, HttpResponseHeaders Headers)
{
    public const string KeyHeader = "X-Probe-Club-Api-Key";
    public const string UserHeader = "X-Probe-User";
    public const string RolesHeader = "X-Probe-Roles";

    /// <summary>The request ran with the identity of an API key.</summary>
    public bool RanAsKey => !string.IsNullOrEmpty(KeyId);

    public static async Task<ApiResponse> From(HttpResponseMessage response)
    {
        var body = await response.Content.ReadAsStringAsync();
        return new ApiResponse(response.StatusCode, body, Header(KeyHeader), Header(UserHeader), Header(RolesHeader) ?? "", response.Headers);

        string? Header(string name) => response.Headers.TryGetValues(name, out var values) ? string.Join(',', values) : null;
    }

    public override string ToString() => string.Create(CultureInfo.InvariantCulture, $"{(int)Status} (key '{KeyId}', user '{UserId}', roles '{Roles}')");
}

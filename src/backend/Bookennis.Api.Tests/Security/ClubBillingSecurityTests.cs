using System.Globalization;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using Bookennis.Domain.Billing;
using FluentAssertions;
using FluentAssertions.Execution;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Bookennis.Api.Tests.Security;

/// <summary>
/// What a club pays the platform, over HTTP: only a signed-in admin of the club sees or changes it, never an API key, a member or
/// the admin of another club; the platform side is for the platform administrator; a module the club does not have answers 412;
/// the billing webhook only takes events signed with its own secret.
/// </summary>
[Collection(ApiSecurityTestGroup.Name)]
public class ClubBillingSecurityTests(ApiSecurityFixture app)
{
    private static string BillingOf(SeededClub club) => $"/api/Clubs/{club.Id}/Billing";

    private async Task<ApiResponse> Send(HttpMethod method, string url, SeededUser user, string? body = null)
    {
        var cookie = await app.Login(user);
        return await app.Send(method, url, body: body, configure: request => request.Headers.TryAddWithoutValidation("Cookie", cookie));
    }

    [Fact]
    public async Task ApiKey_NeverReachesBilling()
    {
        var key = await app.NewKey(app.ClubA);

        using var scope = new AssertionScope();
        foreach (var (method, url) in new[] { (HttpMethod.Get, ""), (HttpMethod.Post, "/modules"), (HttpMethod.Post, "/courts"), (HttpMethod.Post, "/subscription/cancel") })
        {
            var response = await app.Send(method, BillingOf(app.ClubA) + url, key.Bearer, body: "{}");
            response.Status.Should().Be(HttpStatusCode.Unauthorized, url);
            response.RanAsKey.Should().BeFalse(url);
        }
    }

    [Fact]
    public async Task MembersAndTreasurers_CannotSeeOrBuy()
    {
        var before = await app.Fingerprint(app.ClubA);

        using (new AssertionScope())
        {
            foreach (var user in new[] { app.MemberOfA, app.TreasurerOfA, app.ClubA.Member })
            {
                (await Send(HttpMethod.Get, BillingOf(app.ClubA), user)).Status.Should().Be(HttpStatusCode.Forbidden);
                (await Send(HttpMethod.Post, BillingOf(app.ClubA) + "/modules", user, """{"modules":[1]}""")).Status.Should().Be(HttpStatusCode.Forbidden);
                (await Send(HttpMethod.Post, BillingOf(app.ClubA) + "/subscription/cancel", user)).Status.Should().Be(HttpStatusCode.Forbidden);
            }
        }

        (await app.Fingerprint(app.ClubA)).Should().Be(before);
    }

    [Fact]
    public async Task Admin_SeesTheOwnBilling_ButNotThatOfAnotherClub()
    {
        // The admin of club B: not an administrator of the installation (who may open every club for support)
        var own = await Send(HttpMethod.Get, BillingOf(app.ClubB), app.ClubB.Admin);
        own.Status.Should().Be(HttpStatusCode.OK, own.Body);
        own.Body.Should().Contain($"Billing {ApiSecurityFixture.Canary}");

        var before = await app.Fingerprint(app.ClubA);
        var other = await Send(HttpMethod.Get, BillingOf(app.ClubA), app.ClubB.Admin);
        other.Status.Should().Be(HttpStatusCode.Forbidden);
        other.Body.Should().NotContain(ApiSecurityFixture.Marker);
        (await Send(HttpMethod.Post, BillingOf(app.ClubA) + "/subscription/cancel", app.ClubB.Admin)).Status.Should().Be(HttpStatusCode.Forbidden);
        (await Send(HttpMethod.Post, BillingOf(app.ClubA) + "/modules", app.ClubB.Admin, """{"modules":[1]}""")).Status.Should().Be(HttpStatusCode.Forbidden);
        (await app.Fingerprint(app.ClubA)).Should().Be(before);
    }

    [Fact]
    public async Task PlatformSide_IsForThePlatformAdministratorOnly()
    {
        // The admin of club B is not an administrator of the installation
        (await Send(HttpMethod.Get, "/api/Admin/Billing/price-lists", app.ClubB.Admin)).Status.Should().Be(HttpStatusCode.Forbidden);
        (await Send(HttpMethod.Get, $"/api/Admin/Billing/clubs/{app.ClubB.Id}", app.ClubB.Admin)).Status.Should().Be(HttpStatusCode.Forbidden);
        (await Send(HttpMethod.Post, $"/api/Admin/Billing/clubs/{app.ClubB.Id}/grants", app.ClubB.Admin, """{"modules":[0],"validFrom":"2026-01-01"}"""))
            .Status.Should().Be(HttpStatusCode.Forbidden);

        var key = await app.NewKey(app.ClubA);
        (await app.Send(HttpMethod.Get, "/api/Admin/Billing/price-lists", key.Bearer)).Status.Should().BeOneOf(HttpStatusCode.Unauthorized, HttpStatusCode.Forbidden);

        // The admin of club A is one
        (await Send(HttpMethod.Get, "/api/Admin/Billing/price-lists", app.ClubA.Admin)).Status.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task PriceCatalog_IsPublic_AndTellsNothingAboutClubs()
    {
        var catalog = await app.Send(HttpMethod.Get, "/api/Billing/catalog");
        catalog.Status.Should().Be(HttpStatusCode.OK, catalog.Body);
        catalog.Body.Should().Contain("komplett");

        // The price page of the landing page reads it from another origin; nothing else of the billing API may be read that way
        catalog.Headers.GetValues("Access-Control-Allow-Origin").Should().Equal("*");
        var quote = await app.Send(HttpMethod.Post, "/api/Billing/quote", body: """{"courts":4,"members":100,"modules":[]}""");
        quote.Headers.Contains("Access-Control-Allow-Origin").Should().BeFalse();
        catalog.Body.Should().NotContain(ApiSecurityFixture.Canary).And.NotContain(ApiSecurityFixture.Marker);
    }

    [Fact]
    public async Task ModuleTheClubDoesNotHave_Answers412()
    {
        var url = $"/api/Clubs/{app.ClubB.Id}/Statistics/club";
        (await Send(HttpMethod.Get, url, app.ClubB.Admin)).Status.Should().Be(HttpStatusCode.OK);

        await SetModuleEnded(app.ClubB, ClubModule.Statistics, ended: true);
        try
        {
            var response = await Send(HttpMethod.Get, url, app.ClubB.Admin);
            response.Status.Should().Be(HttpStatusCode.PreconditionFailed);
            response.Body.Should().Contain(nameof(BillingErrorCode.ClubModuleNotIncluded));
        }
        finally
        {
            await SetModuleEnded(app.ClubB, ClubModule.Statistics, ended: false);
        }
    }

    [Fact]
    public async Task WithoutMemberManagement_TheBasisKeepsTheListAndTheEnrollment_TheRestAnswers412()
    {
        var club = app.ClubB;
        var members = $"/api/Clubs/{club.Id}/Members";
        var other = club.Member.MemberId;
        var key = await app.NewKey(club);

        await SetModuleEnded(club, ClubModule.MemberManagement, ended: true);
        try
        {
            using var scope = new AssertionScope();

            // The basis: the list with the name search, the member with the enrollment, one's own booking history
            (await Send(HttpMethod.Get, $"{members}?SearchTerm=a", club.Admin)).Status.Should().Be(HttpStatusCode.OK);
            (await Send(HttpMethod.Get, $"{members}/{other}", club.Admin)).Status.Should().Be(HttpStatusCode.OK);
            (await Send(HttpMethod.Get, $"{members}/{other}/BookingHistory?seasonId={club.SeasonId}", club.Member)).Status.Should().Be(HttpStatusCode.OK);
            (await Send(HttpMethod.Get, $"/api/Clubs/{club.Id}/ClubEmailTemplates/0", club.Admin)).Status.Should().Be(HttpStatusCode.OK, "the welcome email is the basis");

            var module = new[]
            {
                $"{members}?HasEmail=true",
                $"{members}?InSeasonIds={club.SeasonId}",
                $"{members}/{other}/overview",
                $"{members}/{other}/BookingHistory?seasonId={club.SeasonId}",
                $"/api/Clubs/{club.Id}/Families",
                $"/api/Clubs/{club.Id}/ClubEmailTemplates/12",
            };
            foreach (var url in module)
            {
                var response = await Send(HttpMethod.Get, url, club.Admin);
                response.Status.Should().Be(HttpStatusCode.PreconditionFailed, url);
                response.Body.Should().Contain(nameof(BillingErrorCode.ClubModuleNotIncluded), url);
            }

            // API keys are the module: a key made before stops working
            var withKey = await app.Send(HttpMethod.Get, members, key.Bearer);
            withKey.Status.Should().Be(HttpStatusCode.Unauthorized);
            withKey.RanAsKey.Should().BeFalse();

            // The list of templates leaves out the emails of the module
            var templates = await Send(HttpMethod.Get, $"/api/Clubs/{club.Id}/ClubEmailTemplates", club.Admin);
            templates.Body.Should().NotContain("MembershipApproved").And.NotContain("\"type\":12");
        }
        finally
        {
            await SetModuleEnded(club, ClubModule.MemberManagement, ended: false);
        }

        (await Send(HttpMethod.Get, $"{members}?HasEmail=true", club.Admin)).Status.Should().Be(HttpStatusCode.OK);
        (await app.Send(HttpMethod.Get, members, key.Bearer)).Status.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task Roles_AreTheBasis_ButARoleOfAModuleNeedsTheModule()
    {
        var club = app.ClubB;
        var roles = $"/api/Clubs/{club.Id}/Members/{club.Member.MemberId}/Roles";

        await SetModuleEnded(club, ClubModule.MemberManagement, ended: true);
        await SetModuleEnded(club, ClubModule.Clubhouse, ended: true);
        try
        {
            using var scope = new AssertionScope();

            // Without Member management the admin still names a trainer (or a second admin)
            (await Send(HttpMethod.Patch, roles, club.Admin, """{"roles":["User","Trainer"]}""")).Status.Should().Be(HttpStatusCode.OK);

            // The host of the clubhouse only with the module Clubhouse
            var host = await Send(HttpMethod.Patch, roles, club.Admin, """{"roles":["User","ClubhouseHost"]}""");
            host.Status.Should().Be(HttpStatusCode.PreconditionFailed);
            host.Body.Should().Contain("RoleNeedsModule");

            // Still admins only
            (await Send(HttpMethod.Patch, roles, club.Member, """{"roles":["User","Admin"]}""")).Status.Should().Be(HttpStatusCode.Forbidden);
        }
        finally
        {
            await Send(HttpMethod.Patch, roles, club.Admin, """{"roles":["User"]}""");
            await SetModuleEnded(club, ClubModule.MemberManagement, ended: false);
            await SetModuleEnded(club, ClubModule.Clubhouse, ended: false);
        }
    }

    [Fact]
    public async Task Webhook_TakesOnlyEventsSignedWithTheBillingSecret()
    {
        var before = await app.Db(c => c.StripeWebhookEvents.CountAsync());
        var payload = EventPayload($"evt_{Guid.NewGuid():N}", account: null);

        var attempts = new Dictionary<string, ApiResponse>
        {
            ["no signature"] = await SendWebhook(payload, null),
            ["garbage"] = await SendWebhook(payload, "t=1,v1=deadbeef"),
            ["signed with the secret of the club payments"] = await SendWebhook(payload, Sign(payload, ApiSecurityFixture.StripeWebhookSecret)),
            ["an old signature"] = await SendWebhook(payload, Sign(payload, ApiSecurityFixture.BillingWebhookSecret, DateTimeOffset.UtcNow.AddHours(-2))),
        };

        using (new AssertionScope())
        {
            foreach (var (what, response) in attempts)
                response.Status.Should().Be(HttpStatusCode.BadRequest, what);
        }

        (await app.Db(c => c.StripeWebhookEvents.CountAsync())).Should().Be(before);
    }

    [Fact]
    public async Task Webhook_IgnoresEventsOfConnectedAccounts()
    {
        var eventId = $"evt_{Guid.NewGuid():N}";
        var payload = EventPayload(eventId, account: "acct_of_a_club");

        var response = await SendWebhook(payload, Sign(payload, ApiSecurityFixture.BillingWebhookSecret));

        response.Status.Should().Be(HttpStatusCode.OK, response.Body);
        (await app.Db(c => c.StripeWebhookEvents.CountAsync(e => e.EventId == eventId))).Should().Be(0);
    }

    [Fact]
    public async Task ClubWithoutBasis_IsLocked_ExceptBillingAndCourtsForItsAdmin()
    {
        var club = app.ClubB;
        var announcements = $"/api/Clubs/{club.Id}/ClubAnnouncements";
        var key = await app.NewKey(club);

        await SetModuleEnded(club, ClubModule.Basis, ended: true);
        try
        {
            using var scope = new AssertionScope();

            // Members and the club admin: everything of the club answers 412
            foreach (var user in new[] { club.Member, club.Admin })
            {
                var locked = await Send(HttpMethod.Get, announcements, user);
                locked.Status.Should().Be(HttpStatusCode.PreconditionFailed);
                locked.Body.Should().Contain(nameof(BillingErrorCode.ClubBasisNotIncluded));
                locked.Body.Should().NotContain(ApiSecurityFixture.Canary);
            }

            // The profile tells the app that the club is locked
            var profile = await Send(HttpMethod.Get, $"/api/Clubs/{club.Id}/ClubProfile", club.Member);
            profile.Status.Should().Be(HttpStatusCode.OK, profile.Body);
            profile.Body.Should().Contain("\"hasBasis\":false");

            // The club admin reaches billing (to choose a plan) and the courts
            (await Send(HttpMethod.Get, BillingOf(club), club.Admin)).Status.Should().Be(HttpStatusCode.OK);
            (await Send(HttpMethod.Get, BillingOf(club) + "/status", club.Admin)).Status.Should().Be(HttpStatusCode.OK);
            (await Send(HttpMethod.Get, $"/api/Clubs/{club.Id}/Courts", club.Admin)).Status.Should().Be(HttpStatusCode.OK);
            (await Send(HttpMethod.Get, BillingOf(club), club.Member)).Status.Should().Be(HttpStatusCode.Forbidden);

            // An API key of a locked club has no modules, so no Member management: it does not authenticate
            var withKey = await app.Send(HttpMethod.Get, announcements, key.Bearer);
            withKey.Status.Should().Be(HttpStatusCode.Unauthorized);
            withKey.RanAsKey.Should().BeFalse();

            // The administrator of the installation supports the club (support mode)
            (await Send(HttpMethod.Get, announcements, app.ClubA.Admin)).Status.Should().Be(HttpStatusCode.OK);
        }
        finally
        {
            await SetModuleEnded(club, ClubModule.Basis, ended: false);
        }

        (await Send(HttpMethod.Get, announcements, club.Member)).Status.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task BillingStatus_IsForTheSignedInAdminOfTheClubOnly()
    {
        var status = BillingOf(app.ClubB) + "/status";
        var key = await app.NewKey(app.ClubB);

        using var scope = new AssertionScope();
        var own = await Send(HttpMethod.Get, status, app.ClubB.Admin);
        own.Status.Should().Be(HttpStatusCode.OK, own.Body);
        own.Body.Should().Contain("\"hasBasis\":true");
        (await Send(HttpMethod.Get, status, app.ClubB.Member)).Status.Should().Be(HttpStatusCode.Forbidden);
        (await Send(HttpMethod.Get, BillingOf(app.ClubA) + "/status", app.ClubB.Admin)).Status.Should().Be(HttpStatusCode.Forbidden);
        var withKey = await app.Send(HttpMethod.Get, status, key.Bearer);
        withKey.Status.Should().Be(HttpStatusCode.Unauthorized);
        withKey.RanAsKey.Should().BeFalse();
    }

    [Fact]
    public async Task ChangeGrantEnd_IsForThePlatformAdministratorOnly()
    {
        var grantId = await app.Db(c => c.ClubModuleGrants.IgnoreQueryFilters().Where(g => g.ClubId == app.ClubB.Id && g.Module == ClubModule.Basis).Select(g => g.Id).FirstAsync());
        var url = $"/api/Admin/Billing/clubs/{app.ClubB.Id}/grants/{grantId}/end";

        var response = await Send(HttpMethod.Put, url, app.ClubB.Admin, """{"validUntil":"2020-01-01"}""");

        response.Status.Should().Be(HttpStatusCode.Forbidden);
        (await app.Db(c => c.ClubModuleGrants.IgnoreQueryFilters().SingleAsync(g => g.Id == grantId))).ValidUntil.Should().BeNull();
    }

    private Task SetModuleEnded(SeededClub club, ClubModule module, bool ended) => app.Db(c =>
    {
        DateOnly? until = ended ? DateOnly.FromDateTime(DateTime.UtcNow).AddDays(-2) : null;
        return c.ClubModuleGrants.IgnoreQueryFilters()
            .Where(g => g.ClubId == club.Id && g.Module == module)
            .ExecuteUpdateAsync(u => u.SetProperty(g => g.ValidUntil, until));
    });

    private Task<ApiResponse> SendWebhook(string payload, string? signature)
        => app.Send(HttpMethod.Post, "/api/Billing/Webhook", body: payload, configure: request =>
        {
            if (signature is not null)
                request.Headers.TryAddWithoutValidation("Stripe-Signature", signature);
        });

    private static string EventPayload(string eventId, string? account)
    {
        var accountJson = account is null ? "null" : $"\"{account}\"";
        return $$"""
            {
              "id": "{{eventId}}", "object": "event", "api_version": "2025-01-27.acacia", "created": {{DateTimeOffset.UtcNow.ToUnixTimeSeconds()}},
              "type": "invoice.paid", "account": {{accountJson}}, "livemode": false, "pending_webhooks": 1,
              "data": { "object": { "id": "in_unknown_{{eventId}}", "object": "invoice" } }
            }
            """;
    }

    private static string Sign(string payload, string secret, DateTimeOffset? at = null)
    {
        var timestamp = (at ?? DateTimeOffset.UtcNow).ToUnixTimeSeconds().ToString(CultureInfo.InvariantCulture);
        var hash = HMACSHA256.HashData(Encoding.UTF8.GetBytes(secret), Encoding.UTF8.GetBytes($"{timestamp}.{payload}"));
        return $"t={timestamp},v1={Convert.ToHexStringLower(hash)}";
    }
}

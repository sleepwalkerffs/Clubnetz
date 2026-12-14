using System.Net;
using System.Text.Json;
using FluentAssertions;
using FluentAssertions.Execution;
using Xunit;

namespace Bookennis.Api.Tests.Security;

/// <summary>
/// The member import over HTTP: only a signed-in admin of the club (never an API key, never another club's admin), it changes nothing of
/// another club, and it never tells the club whether an email has an account or what is stored in it.
/// </summary>
[Collection(ApiSecurityTestGroup.Name)]
public class MemberImportSecurityTests(ApiSecurityFixture app)
{
    private static string ImportOf(SeededClub club) => $"/api/Clubs/{club.Id}/MemberImport";

    private static string Body(string email, bool confirmed = true) => $$"""
        {"rows":[{"rowNumber":2,"firstName":"Imported","lastName":"Person","email":"{{email}}","birthday":"1980-05-01","gender":"w"}],
         "defaultGender":2,"enrollInActiveSeason":false,"confirmedProcessingAllowed":{{(confirmed ? "true" : "false")}}}
        """;

    private async Task<ApiResponse> Send(HttpMethod method, string url, SeededUser user, string? body = null)
    {
        var cookie = await app.Login(user);
        return await app.Send(method, url, body: body, configure: request => request.Headers.TryAddWithoutValidation("Cookie", cookie));
    }

    private static (HttpMethod Method, string Path, string? Body)[] Actions() =>
    [
        (HttpMethod.Post, "file", null),
        (HttpMethod.Post, "preview", Body("attack@example.com")),
        (HttpMethod.Post, "", Body("attack@example.com")),
        (HttpMethod.Get, "invitations", null),
        (HttpMethod.Post, "invitations", """{"includeInvited":true}"""),
    ];

    [Fact]
    public async Task ApiKey_NeverReachesTheImport()
    {
        var key = await app.NewKey(app.ClubA);
        var before = await app.Fingerprint(app.ClubA);

        using var scope = new AssertionScope();
        foreach (var (method, path, body) in Actions())
        {
            var response = await app.Send(method, $"{ImportOf(app.ClubA)}/{path}".TrimEnd('/'), key.Bearer, body);
            response.Status.Should().Be(HttpStatusCode.Unauthorized, $"{method} {path}");
        }

        (await app.Fingerprint(app.ClubA)).Should().Be(before);
    }

    [Fact]
    public async Task EveryoneButTheAdmin_IsForbidden()
    {
        var before = await app.Fingerprint(app.ClubA);

        using var scope = new AssertionScope();
        foreach (var user in new[] { app.MemberOfA, app.TreasurerOfA, app.SportsDirectorOfA, app.AuditorOfA, app.HostOfA })
        {
            foreach (var (method, path, body) in Actions())
            {
                var response = await Send(method, $"{ImportOf(app.ClubA)}/{path}".TrimEnd('/'), user, body);
                response.Status.Should().Be(HttpStatusCode.Forbidden, $"{method} {path} as {user.UserId}");
            }
        }

        (await app.Fingerprint(app.ClubA)).Should().Be(before);
    }

    [Fact]
    public async Task TheAdminOfAnotherClub_IsForbidden()
    {
        var before = await app.Fingerprint(app.ClubA);

        using var scope = new AssertionScope();
        foreach (var (method, path, body) in Actions())
        {
            var response = await Send(method, $"{ImportOf(app.ClubA)}/{path}".TrimEnd('/'), app.ClubB.Admin, body);
            response.Status.Should().Be(HttpStatusCode.Forbidden, $"{method} {path}");
        }

        (await app.Fingerprint(app.ClubA)).Should().Be(before);
    }

    [Fact]
    public async Task TheEmailOfAnotherClubsMember_RevealsNothing_AndDoesNotAddThem()
    {
        var clubB = await app.Fingerprint(app.ClubB);

        var preview = await Send(HttpMethod.Post, $"{ImportOf(app.ClubA)}/preview", app.ClubA.Admin, Body(app.ClubB.Member.Email));
        var unknown = await Send(HttpMethod.Post, $"{ImportOf(app.ClubA)}/preview", app.ClubA.Admin, Body("nobody-at-all@example.com"));

        preview.Status.Should().Be(HttpStatusCode.OK);
        preview.Body.Should().NotContain(ApiSecurityFixture.Canary, "the club must not learn the name of an account outside it");
        Row(preview).Should().Be(Row(unknown), "a registered address looks like any new one");

        var import = await Send(HttpMethod.Post, ImportOf(app.ClubA), app.ClubA.Admin, Body(app.ClubB.Member.Email));
        import.Status.Should().Be(HttpStatusCode.OK);
        import.Body.Should().NotContain(ApiSecurityFixture.Canary);

        // Club B and the account are unchanged; the person is invited to join club A, not added to it
        (await app.Fingerprint(app.ClubB)).Should().Be(clubB);
        var members = await Send(HttpMethod.Get, $"/api/Clubs/{app.ClubA.Id}/Members?page=1&pageSize=200", app.ClubA.Admin);
        members.Body.Should().NotContain(ApiSecurityFixture.Canary);
    }

    [Fact]
    public async Task Import_WithoutTheConfirmation_IsRefused()
    {
        var before = await app.Fingerprint(app.ClubA);

        var response = await Send(HttpMethod.Post, ImportOf(app.ClubA), app.ClubA.Admin, Body("unconfirmed@example.com", confirmed: false));

        response.Status.Should().Be(HttpStatusCode.PreconditionFailed);
        (await app.Fingerprint(app.ClubA)).Should().Be(before);
    }

    /// <summary>What the preview says about the one row, without the email itself.</summary>
    private static string Row(ApiResponse response)
    {
        using var json = JsonDocument.Parse(response.Body);
        var row = json.RootElement.GetProperty("rows")[0];
        return $"{row.GetProperty("status")} {row.GetProperty("issues")} {row.GetProperty("accountName")} {row.GetProperty("parentName")}";
    }
}

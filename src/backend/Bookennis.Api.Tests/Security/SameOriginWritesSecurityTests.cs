using System.Net;
using System.Net.Http.Headers;
using FluentAssertions;
using Xunit;

namespace Bookennis.Api.Tests.Security;

/// <summary>
/// A page on another site or on another subdomain of ours (demo, stage, a review environment) must not be able to change
/// something with the cookie of a signed-in visitor. An upload form needs no CORS preflight, so the API refuses it itself.
/// </summary>
[Collection(ApiSecurityTestGroup.Name)]
public class SameOriginWritesSecurityTests(ApiSecurityFixture app)
{
    private string MissingClaim => $"/api/Clubs/{app.ClubA.Id}/ExpenseClaims/999999";

    [Theory]
    [InlineData("same-site")]
    [InlineData("cross-site")]
    public async Task WriteWithTheCookie_FromAnotherOrigin_IsRefused(string site)
    {
        var cookie = await app.Login(app.ClubA.Member);

        var delete = await app.Send(HttpMethod.Delete, MissingClaim, configure: From(cookie, site));
        delete.Status.Should().Be(HttpStatusCode.Forbidden);

        // The case the check is for: a form on a sibling subdomain posting a receipt in the visitor's name
        var upload = await app.Send(HttpMethod.Post, $"/api/Clubs/{app.ClubA.Id}/ExpenseClaims", configure: request =>
        {
            From(cookie, site)(request);
            var file = new ByteArrayContent([0x89, 0x50, 0x4E, 0x47]);
            file.Headers.ContentType = new MediaTypeHeaderValue("image/png");
            request.Content = new MultipartFormDataContent { { file, "files", "attack.png" }, { new StringContent("Attack"), "purpose" } };
        });
        upload.Status.Should().Be(HttpStatusCode.Forbidden);
    }

    [Theory]
    [InlineData("same-origin")]
    [InlineData("none")]
    [InlineData(null)]
    public async Task WriteWithTheCookie_FromTheAppItself_PassesTheCheck(string? site)
    {
        var cookie = await app.Login(app.ClubA.Member);

        var delete = await app.Send(HttpMethod.Delete, MissingClaim, configure: From(cookie, site));
        delete.Status.Should().Be(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task ReadsAndRequestsWithoutTheCookie_AreNotAffected()
    {
        var cookie = await app.Login(app.ClubA.Member);

        (await app.Send(HttpMethod.Get, "/api/Profile", configure: From(cookie, "cross-site"))).Status.Should().Be(HttpStatusCode.OK);

        // No cookie, nothing to ride on: the usual answer for "not signed in", e.g. for a club API key or a webhook
        (await app.Send(HttpMethod.Delete, MissingClaim, configure: From(cookie: null, "cross-site"))).Status.Should().Be(HttpStatusCode.Unauthorized);
    }

    private static Action<HttpRequestMessage> From(string? cookie, string? site) => request =>
    {
        if (cookie is not null)
            request.Headers.Add("Cookie", cookie);
        if (site is not null)
            request.Headers.Add("Sec-Fetch-Site", site);
    };
}

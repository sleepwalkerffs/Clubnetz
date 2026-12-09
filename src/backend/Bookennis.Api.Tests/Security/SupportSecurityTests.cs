using System.Net;
using System.Text.Json;
using Bookennis.Api.Business.Support;
using Bookennis.Shared.Controller.Support;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Bookennis.Api.Tests.Security;

/// <summary>
/// Writing to the support of the platform (<see cref="ContactSupport"/>): only the staff roles of the club, signed in with the cookie,
/// never a plain member, another club or an API key. The stored requests are only for platform administrators.
/// </summary>
[Collection(ApiSecurityTestGroup.Name)]
public class SupportSecurityTests(ApiSecurityFixture app)
{
    private static string Url(int clubId) => $"/api/Clubs/{clubId}/Support";

    private static readonly string Body = JsonSerializer.Serialize(new ContactSupportRequest
    {
        Subject = "Security test",
        Message = "Please ignore.",
        Page = "/clubs/1",
        Browser = "Security tests",
    }, JsonSerializerOptions.Web);

    private async Task<ApiResponse> Post(int clubId, string? cookie = null, string? authorization = null, string? body = null)
        => await app.Send(HttpMethod.Post, Url(clubId), authorization, body ?? Body, request =>
        {
            if (cookie is not null)
                request.Headers.TryAddWithoutValidation("Cookie", cookie);
            // Every test comes from an address of its own, so the email limit per address does not decide the result
            request.Headers.Add("X-Forwarded-For", $"10.89.{Random.Shared.Next(250)}.{Random.Shared.Next(1, 250)}");
        });

    [Fact]
    public async Task Anonymous_CannotWriteToSupport()
        => (await Post(app.ClubA.Id)).Status.Should().Be(HttpStatusCode.Unauthorized);

    [Fact]
    public async Task PlainMember_CannotWriteToSupport()
        => (await Post(app.ClubA.Id, await app.Login(app.MemberOfA))).Status.Should().Be(HttpStatusCode.Forbidden);

    [Fact]
    public async Task RolesThatAreNotStaff_CannotWriteToSupport()
    {
        (await Post(app.ClubA.Id, await app.Login(app.HostOfA))).Status.Should().Be(HttpStatusCode.Forbidden, "the clubhouse host is not a staff role");
        (await Post(app.ClubA.Id, await app.Login(app.AuditorOfA))).Status.Should().Be(HttpStatusCode.Forbidden, "the auditor is not a staff role");
    }

    [Fact]
    public async Task StaffRoles_WriteToSupport()
    {
        var response = await Post(app.ClubA.Id, await app.Login(app.TreasurerOfA));
        response.Status.Should().Be(HttpStatusCode.OK);
        var id = int.Parse(response.Body);
        (await app.Db(context => context.SupportRequests.IgnoreQueryFilters()
                .AnyAsync(r => r.Id == id && r.ClubId == app.ClubA.Id && r.UserId == app.TreasurerOfA.UserId)))
            .Should().BeTrue("the request is stored for the club and the sender of the route and the cookie");
        (await Post(app.ClubA.Id, await app.Login(app.SportsDirectorOfA))).Status.Should().Be(HttpStatusCode.OK);
        var admin = await app.NewAdmin(app.ClubA);
        (await Post(app.ClubA.Id, await app.SignInAgain(admin))).Status.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task AdminOfAnotherClub_CannotWriteInTheNameOfThisClub()
    {
        var adminOfB = await app.NewAdmin(app.ClubB);

        var response = await Post(app.ClubA.Id, await app.SignInAgain(adminOfB));

        response.Status.Should().Be(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task ApiKeyOfTheClub_CannotWriteToSupport()
    {
        var key = await app.NewKey(app.ClubA);

        var response = await Post(app.ClubA.Id, authorization: key.Bearer);

        response.Status.Should().BeOneOf(HttpStatusCode.Unauthorized, HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task EmptyMessage_IsRefusedAndNotAServerError()
    {
        var body = Body.Replace("\"message\":\"Please ignore.\"", "\"message\":null");

        var response = await Post(app.ClubA.Id, await app.Login(app.TreasurerOfA), body: body);

        response.Status.Should().BeOneOf(HttpStatusCode.BadRequest, HttpStatusCode.PreconditionFailed);
    }

    // ---------- the admin list ----------

    [Fact]
    public async Task OnlyPlatformAdministrators_SeeAndCloseSupportRequests()
    {
        var created = await Post(app.ClubA.Id, await app.Login(app.TreasurerOfA));
        var id = int.Parse(created.Body);
        var key = await app.NewKey(app.ClubA);

        foreach (var cookie in new[] { await app.Login(app.TreasurerOfA), await app.SignInAgain(await app.NewAdmin(app.ClubB)), await app.Login(app.MemberOfA) })
        {
            (await AdminSend(HttpMethod.Get, "/api/Admin/SupportRequests", cookie)).Status.Should().Be(HttpStatusCode.Forbidden);
            (await AdminSend(HttpMethod.Get, $"/api/Admin/SupportRequests/{id}", cookie)).Status.Should().Be(HttpStatusCode.Forbidden);
            (await AdminSend(HttpMethod.Post, $"/api/Admin/SupportRequests/{id}/Done", cookie)).Status.Should().Be(HttpStatusCode.Forbidden);
        }

        (await AdminSend(HttpMethod.Get, "/api/Admin/SupportRequests", null)).Status.Should().Be(HttpStatusCode.Unauthorized);
        (await app.Send(HttpMethod.Get, "/api/Admin/SupportRequests", key.Bearer)).Status.Should().BeOneOf(HttpStatusCode.Unauthorized, HttpStatusCode.Forbidden);
        (await app.Send(HttpMethod.Post, $"/api/Admin/SupportRequests/{id}/Done", key.Bearer)).Status.Should().BeOneOf(HttpStatusCode.Unauthorized, HttpStatusCode.Forbidden);
        (await app.Db(context => context.SupportRequests.IgnoreQueryFilters().AnyAsync(r => r.Id == id && r.DoneAt == null))).Should().BeTrue();

        // ClubA.Admin is a platform administrator
        var admin = await app.Login(app.ClubA.Admin);
        var list = await AdminSend(HttpMethod.Get, "/api/Admin/SupportRequests?filter=Open", admin);
        list.Status.Should().Be(HttpStatusCode.OK);
        list.Body.Should().Contain($"\"id\":{id}");
        (await AdminSend(HttpMethod.Post, $"/api/Admin/SupportRequests/{id}/Done", admin)).Status.Should().Be(HttpStatusCode.OK);
        (await app.Db(context => context.SupportRequests.IgnoreQueryFilters().AnyAsync(r => r.Id == id && r.DoneAt != null))).Should().BeTrue();
    }

    private Task<ApiResponse> AdminSend(HttpMethod method, string url, string? cookie)
        => app.Send(method, url, configure: request =>
        {
            if (cookie is not null)
                request.Headers.TryAddWithoutValidation("Cookie", cookie);
        });
}

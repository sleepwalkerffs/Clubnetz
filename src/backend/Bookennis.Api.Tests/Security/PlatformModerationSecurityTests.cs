using System.Net;
using Bookennis.Api.Business.Account;
using Bookennis.Api.Business.Admin;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Bookennis.Api.Tests.Security;

/// <summary>
/// Platform administrators block users (<see cref="SetAdminUserBlocked"/>) and deactivate clubs (<see cref="SetAdminClubDeactivated"/>):
/// only they may, a blocked user is out at once (session, sign-in, API keys), and a deactivated club is closed to everybody but them.
/// </summary>
[Collection(ApiSecurityTestGroup.Name)]
public class PlatformModerationSecurityTests(ApiSecurityFixture app)
{
    private static Action<HttpRequestMessage> As(string? cookie, string address) => request =>
    {
        if (cookie is not null)
            request.Headers.Add("Cookie", cookie);
        request.Headers.Add("X-Forwarded-For", address);
    };

    private async Task<ApiResponse> AsPlatformAdmin(string url)
        => await app.Send(HttpMethod.Post, url, configure: As(await app.Login(app.ClubA.Admin), "10.92.0.1"));

    // ---------- who may ----------

    [Fact]
    public async Task ClubAdminAndMember_CannotBlockUsersOrDeactivateClubs()
    {
        var target = await app.NewAdmin(app.ClubB);
        foreach (var user in new[] { app.ClubB.Admin, app.MemberOfA })
        {
            var cookie = await app.Login(user);
            (await app.Send(HttpMethod.Post, $"/api/Admin/Users/{target.UserId}/Block", configure: As(cookie, "10.92.0.2"))).Status.Should().Be(HttpStatusCode.Forbidden);
            (await app.Send(HttpMethod.Post, $"/api/Admin/Clubs/{app.ClubB.Id}/Deactivate", configure: As(cookie, "10.92.0.2"))).Status.Should().Be(HttpStatusCode.Forbidden);
        }

        (await IsBlocked(target.UserId)).Should().BeFalse();
        (await IsDeactivated(app.ClubB.Id)).Should().BeFalse();
    }

    [Fact]
    public async Task PlatformAdministrator_CannotBeBlocked()
    {
        var response = await AsPlatformAdmin($"/api/Admin/Users/{app.ClubA.Admin.UserId}/Block");

        response.Status.Should().Be(HttpStatusCode.PreconditionFailed);
        response.Body.Should().Contain(nameof(SetAdminUserBlocked.ErrorCode.PlatformAdministratorCannotBeBlocked));
        (await IsBlocked(app.ClubA.Admin.UserId)).Should().BeFalse();
    }

    // ---------- blocked user ----------

    [Fact]
    public async Task BlockedUser_IsSignedOutAtOnceAndCannotSignInUntilUnblocked()
    {
        var user = await app.NewAdmin(app.ClubB);
        var cookie = await app.SignInAgain(user);
        (await app.Send(HttpMethod.Get, "/api/Profile", configure: As(cookie, "10.92.1.1"))).Status.Should().Be(HttpStatusCode.OK);

        (await AsPlatformAdmin($"/api/Admin/Users/{user.UserId}/Block")).Status.Should().Be(HttpStatusCode.OK);

        (await app.Send(HttpMethod.Get, "/api/Profile", configure: As(cookie, "10.92.1.1"))).Status.Should().Be(HttpStatusCode.Unauthorized);
        var login = await Login(user, ApiSecurityFixture.Password, "10.92.1.2");
        login.Status.Should().Be(HttpStatusCode.PreconditionFailed);
        login.Body.Should().Contain(nameof(LoginUser.ErrorCode.AccountBlocked));

        // A wrong password does not tell that the account is blocked
        var wrong = await Login(user, "Wrong-Password-1!", "10.92.1.3");
        wrong.Body.Should().NotContain(nameof(LoginUser.ErrorCode.AccountBlocked));

        (await AsPlatformAdmin($"/api/Admin/Users/{user.UserId}/Unblock")).Status.Should().Be(HttpStatusCode.OK);
        (await Login(user, ApiSecurityFixture.Password, "10.92.1.4")).Status.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task ApiKeyOfABlockedUser_StopsWorking()
    {
        var admin = await app.NewAdmin(app.ClubA);
        var key = await app.NewKey(app.ClubA, admin.UserId);
        var url = $"/api/Clubs/{app.ClubA.Id}/Courts";
        (await app.Send(HttpMethod.Get, url, key.Bearer)).Status.Should().Be(HttpStatusCode.OK);

        (await AsPlatformAdmin($"/api/Admin/Users/{admin.UserId}/Block")).Status.Should().Be(HttpStatusCode.OK);

        (await app.Send(HttpMethod.Get, url, key.Bearer)).Status.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task BlockedUser_CannotBeImpersonated()
    {
        var user = await app.NewAdmin(app.ClubB);
        (await AsPlatformAdmin($"/api/Admin/Users/{user.UserId}/Block")).Status.Should().Be(HttpStatusCode.OK);

        var response = await AsPlatformAdmin($"/api/Admin/Users/{user.UserId}/Impersonate");

        response.Status.Should().Be(HttpStatusCode.PreconditionFailed);
        response.Body.Should().Contain(nameof(ImpersonateUser.ErrorCode.UserBlocked));
    }

    // ---------- deactivated club ----------

    [Fact]
    public async Task DeactivatedClub_IsClosedToItsMembersAdminsAndKeys_ButNotToPlatformAdministrators()
    {
        var club = await app.NewClub("DEACTIVATED", sharesPlayers: false);
        var admin = await app.SignInAgain(club.Admin);
        var member = await app.SignInAgain(club.Member);
        var key = await app.NewKey(club);
        var courts = $"/api/Clubs/{club.Id}/Courts";
        (await app.Send(HttpMethod.Get, courts, configure: As(member, "10.92.2.1"))).Status.Should().Be(HttpStatusCode.OK);
        var before = await app.Fingerprint(app.ClubA);

        (await AsPlatformAdmin($"/api/Admin/Clubs/{club.Id}/Deactivate")).Status.Should().Be(HttpStatusCode.OK);

        foreach (var cookie in new[] { admin, member })
        {
            var refused = await app.Send(HttpMethod.Get, courts, configure: As(cookie, "10.92.2.2"));
            refused.Status.Should().Be(HttpStatusCode.PreconditionFailed);
            refused.Body.Should().Contain(nameof(ClubDeactivationErrorCode.ClubDeactivated));
            // The billing, open in a locked club, stays closed too
            (await app.Send(HttpMethod.Get, $"/api/Clubs/{club.Id}/Billing", configure: As(cookie, "10.92.2.2"))).Status.Should().NotBe(HttpStatusCode.OK);
        }

        var profile = await app.Send(HttpMethod.Get, $"/api/Clubs/{club.Id}/ClubProfile", configure: As(member, "10.92.2.3"));
        profile.Status.Should().Be(HttpStatusCode.OK);
        profile.Body.Should().Contain("\"isDeactivated\":true");

        // The club information is read for the deactivated page, but not changed
        (await app.Send(HttpMethod.Get, $"/api/Clubs/{club.Id}", configure: As(member, "10.92.2.3"))).Status.Should().Be(HttpStatusCode.OK);
        var change = await app.Send(HttpMethod.Post, $"/api/Clubs/{club.Id}", body: "{}", configure: As(admin, "10.92.2.3"));
        change.Status.Should().NotBe(HttpStatusCode.OK);

        (await app.Send(HttpMethod.Get, courts, key.Bearer)).Status.Should().Be(HttpStatusCode.Unauthorized);

        // Support mode keeps the whole club, its modules included
        var platformAdmin = await app.Login(app.ClubA.Admin);
        (await app.Send(HttpMethod.Get, courts, configure: As(platformAdmin, "10.92.2.4"))).Status.Should().Be(HttpStatusCode.OK);
        (await app.Send(HttpMethod.Get, $"/api/Clubs/{club.Id}/ClubApiKeys", configure: As(platformAdmin, "10.92.2.4"))).Status.Should().Be(HttpStatusCode.OK);
        var supportProfile = await app.Send(HttpMethod.Get, $"/api/Clubs/{club.Id}/ClubProfile", configure: As(platformAdmin, "10.92.2.4"));
        supportProfile.Body.Should().Contain("\"hasBasis\":true");

        // Not offered to join, and joining it directly is refused
        var available = await app.Send(HttpMethod.Get, "/api/Profile/AvailableClubs", configure: As(await app.Login(app.MemberOfA), "10.92.2.5"));
        available.Body.Should().NotContain("DEACTIVATED");
        var join = await app.Send(HttpMethod.Post, "/api/Profile/BecomeClubMember", body: $$"""{"clubId":{{club.Id}}}""", configure: As(await app.Login(app.MemberOfA), "10.92.2.5"));
        join.Status.Should().Be(HttpStatusCode.PreconditionFailed);
        join.Body.Should().Contain(nameof(ClubDeactivationErrorCode.ClubDeactivated));
        (await app.Db(context => context.ClubMembers.IgnoreQueryFilters().AnyAsync(m => m.ClubId == club.Id && m.UserId == app.MemberOfA.UserId))).Should().BeFalse();

        (await app.Fingerprint(app.ClubA)).Should().Be(before);

        (await AsPlatformAdmin($"/api/Admin/Clubs/{club.Id}/Activate")).Status.Should().Be(HttpStatusCode.OK);
        (await app.Send(HttpMethod.Get, courts, configure: As(member, "10.92.2.6"))).Status.Should().Be(HttpStatusCode.OK);
    }

    private async Task<ApiResponse> Login(SeededUser user, string password, string address)
        => await app.Send(HttpMethod.Post, "/api/Account/Login",
            body: $$"""{"email":"{{user.Email}}","password":"{{password}}","rememberMe":false}""", configure: As(null, address));

    private Task<bool> IsBlocked(int userId) => app.Db(context => context.Users.AnyAsync(u => u.Id == userId && u.BlockedAt != null));

    private Task<bool> IsDeactivated(int clubId) => app.Db(context => context.Clubs.IgnoreQueryFilters().AnyAsync(c => c.Id == clubId && c.DeactivatedAt != null));
}

using System.Net;
using FluentAssertions;
using FluentAssertions.Execution;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Bookennis.Api.Tests.Security;

/// <summary>
/// Attacks on the accounts over HTTP: the sign-in and the password reset don't reveal which addresses are registered, every password
/// check runs into the lockout (also the one of a session that was taken over), and the admin panel is closed to everybody but the
/// platform administrators.
/// </summary>
[Collection(ApiSecurityTestGroup.Name)]
public class AccountSecurityTests(ApiSecurityFixture app)
{
    private static Action<HttpRequestMessage> From(string address, string? cookie = null) => request =>
    {
        if (cookie is not null)
            request.Headers.Add("Cookie", cookie);
        request.Headers.Add("X-Forwarded-For", address);
    };

    [Fact]
    public async Task SignIn_AnswersAnUnknownAddressLikeAWrongPassword()
    {
        var user = await app.NewAdmin(app.ClubA);

        var unknown = await app.Send(HttpMethod.Post, "/api/Account/Login",
            body: """{"email":"nobody-at-all@security.test","password":"Wrong-1234!","rememberMe":false}""", configure: From("10.93.0.1"));
        var wrongPassword = await app.Send(HttpMethod.Post, "/api/Account/Login",
            body: $$"""{"email":"{{user.Email}}","password":"Wrong-1234!","rememberMe":false}""", configure: From("10.93.0.1"));

        unknown.Status.Should().Be(HttpStatusCode.PreconditionFailed);
        wrongPassword.Status.Should().Be(unknown.Status);
        wrongPassword.Body.Should().Be(unknown.Body);
    }

    [Fact]
    public async Task ForgotPassword_AnswersTheSameForKnownAndUnknownAddresses()
    {
        var user = await app.NewAdmin(app.ClubA);

        var unknown = await app.Send(HttpMethod.Post, "/api/Account/Password/Reset", body: """{"email":"nobody-at-all@security.test"}""", configure: From("10.93.0.2"));
        var known = await app.Send(HttpMethod.Post, "/api/Account/Password/Reset", body: $$"""{"email":"{{user.Email}}"}""", configure: From("10.93.0.2"));

        unknown.Status.Should().Be(HttpStatusCode.OK);
        known.Status.Should().Be(unknown.Status);
        known.Body.Should().Be(unknown.Body);
    }

    [Fact]
    public async Task ResetPassword_WithAMadeUpToken_ChangesNothing_AndAnswersLikeForAnUnknownAddress()
    {
        var user = await app.NewAdmin(app.ClubA);
        var hashBefore = await PasswordHash(user.UserId);

        var known = await app.Send(HttpMethod.Post, "/api/Account/Password/Reset/Confirm",
            body: $$"""{"email":"{{user.Email}}","token":"made-up","newPassword":"Taken-Over-1234!"}""", configure: From("10.93.0.3"));
        var unknown = await app.Send(HttpMethod.Post, "/api/Account/Password/Reset/Confirm",
            body: """{"email":"nobody-at-all@security.test","token":"made-up","newPassword":"Taken-Over-1234!"}""", configure: From("10.93.0.3"));

        known.Status.Should().Be(HttpStatusCode.PreconditionFailed);
        unknown.Status.Should().Be(known.Status);
        unknown.Body.Should().Be(known.Body);
        (await PasswordHash(user.UserId)).Should().Be(hashBefore);
    }

    [Fact]
    public async Task ChangePassword_GuessingTheCurrentPassword_RunsIntoTheLockout()
    {
        // Whoever takes over a session must not be able to try passwords there without limit
        var user = await app.NewAdmin(app.ClubA);
        // Accounts made by the app have the lockout switched on, the seeded ones not
        await app.Db(c => c.Users.Where(u => u.Id == user.UserId).ExecuteUpdateAsync(s => s.SetProperty(u => u.LockoutEnabled, true)));
        var cookie = await app.SignInAgain(user);

        for (var i = 0; i < 5; i++)
        {
            var guess = await app.Send(HttpMethod.Post, "/api/Profile/ChangePassword",
                body: $$"""{"currentPassword":"Guess-{{i}}-1234!","newPassword":"Taken-Over-1234!"}""", configure: From("10.93.0.4", cookie));
            guess.Status.Should().Be(HttpStatusCode.PreconditionFailed, guess.Body);
        }

        // Locked: now even the right password is refused, here and at the sign-in
        var right = await app.Send(HttpMethod.Post, "/api/Profile/ChangePassword",
            body: $$"""{"currentPassword":"{{ApiSecurityFixture.Password}}","newPassword":"Taken-Over-1234!"}""", configure: From("10.93.0.4", cookie));
        right.Status.Should().Be(HttpStatusCode.PreconditionFailed);
        right.Body.Should().Contain("LockedOut");

        var signIn = await app.Send(HttpMethod.Post, "/api/Account/Login",
            body: $$"""{"email":"{{user.Email}}","password":"{{ApiSecurityFixture.Password}}","rememberMe":false}""", configure: From("10.93.0.5"));
        signIn.Status.Should().Be(HttpStatusCode.PreconditionFailed);
        signIn.Body.Should().Contain("LockedOut");
    }

    [Fact]
    public async Task SignIn_GuessingThePassword_RunsIntoTheLockout()
    {
        var user = await app.NewAdmin(app.ClubA);
        await app.Db(c => c.Users.Where(u => u.Id == user.UserId).ExecuteUpdateAsync(s => s.SetProperty(u => u.LockoutEnabled, true)));

        // A new address for every guess: the per address limit is not what stops this
        for (var i = 0; i < 5; i++)
        {
            var guess = await app.Send(HttpMethod.Post, "/api/Account/Login",
                body: $$"""{"email":"{{user.Email}}","password":"Guess-{{i}}-1234!","rememberMe":false}""", configure: From($"10.93.2.{i + 1}"));
            guess.Status.Should().Be(HttpStatusCode.PreconditionFailed);
        }

        var right = await app.Send(HttpMethod.Post, "/api/Account/Login",
            body: $$"""{"email":"{{user.Email}}","password":"{{ApiSecurityFixture.Password}}","rememberMe":false}""", configure: From("10.93.2.9"));
        right.Status.Should().Be(HttpStatusCode.PreconditionFailed);
        right.Body.Should().Contain("LockedOut");
    }

    [Fact]
    public async Task AdminPanel_IsClosedToEverybodyButPlatformAdministrators_OnEveryEndpoint()
    {
        // The admin of club B is a club admin, not a platform administrator; a key of club A is ignored outside the club routes
        var clubAdmin = await app.Login(app.ClubB.Admin);
        var key = await app.NewKey(app.ClubA);
        var adminEndpoints = ApiEndpoint.All(app.Services).Where(e => e.Template.StartsWith("api/Admin/", StringComparison.OrdinalIgnoreCase)).ToList();
        adminEndpoints.Count.Should().BeGreaterThan(40, "the sweep has to see the whole admin panel");
        var before = await app.Fingerprint(app.ClubA);

        using (new AssertionScope())
        {
            foreach (var endpoint in adminEndpoints)
            {
                var url = endpoint.Url(app.ClubA.Id, app.ClubA);
                var body = endpoint.HasBody && !endpoint.TakesUpload ? "{}" : null;

                var anonymous = await app.Send(new HttpMethod(endpoint.Method), url, body: body, configure: From("10.93.1.1"));
                var asClubAdmin = await app.Send(new HttpMethod(endpoint.Method), url, body: body, configure: From("10.93.1.2", clubAdmin));
                var withKey = await app.Send(new HttpMethod(endpoint.Method), url, key.Bearer, body, From("10.93.1.3"));

                anonymous.Status.Should().Be(HttpStatusCode.Unauthorized, endpoint.ToString());
                ((int)asClubAdmin.Status).Should().BeOneOf([403, 415], endpoint.ToString());
                withKey.Status.Should().Be(HttpStatusCode.Unauthorized, endpoint.ToString());
                withKey.RanAsKey.Should().BeFalse(endpoint.ToString());
                asClubAdmin.Body.Should().NotContain(ApiSecurityFixture.Marker, endpoint.ToString());
            }
        }

        (await app.Fingerprint(app.ClubA)).Should().Be(before);
    }

    private Task<string?> PasswordHash(int userId) => app.Db(c => c.Users.Where(u => u.Id == userId).Select(u => u.PasswordHash).SingleAsync());
}

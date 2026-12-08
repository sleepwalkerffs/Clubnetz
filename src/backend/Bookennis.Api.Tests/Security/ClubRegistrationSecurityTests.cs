using System.Net;
using System.Text.Json;
using Bookennis.Api.Business.Clubs;
using Bookennis.Global.Intervals;
using Bookennis.Shared.Controller.ClubRegistration;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Bookennis.Api.Tests.Security;

/// <summary>
/// A club registers itself (<see cref="RegisterClub"/>): only a signed-in user with a confirmed email, at most one club a week, and
/// the registration never touches an existing club. API keys are turned away by the sweep in <see cref="ClubApiKeySecurityTests"/>.
/// </summary>
[Collection(ApiSecurityTestGroup.Name)]
public class ClubRegistrationSecurityTests(ApiSecurityFixture app)
{
    private const string Url = "/api/ClubRegistration";

    private static string Body(string name) => JsonSerializer.Serialize(new RegisterClubRequest
    {
        Name = name,
        MainSport = Bookennis.Shared.Controller.Shared.Sport.Tennis,
        Country = Bookennis.Shared.Controller.Shared.Country.Austria,
        TimeZoneId = "Europe/Vienna",
        Currency = "EUR",
        OpeningHours = new TimeOnlyInterval(new TimeOnly(8, 0), new TimeOnly(22, 0)),
        PrimeTimeHours = new TimeOnlyInterval(new TimeOnly(17, 0), new TimeOnly(20, 0)),
        CourtCount = 2,
        SeasonStart = DateOnly.FromDateTime(DateTime.UtcNow),
        SeasonEnd = DateOnly.FromDateTime(DateTime.UtcNow).AddMonths(6),
    }, JsonSerializerOptions.Web);

    private async Task<ApiResponse> Register(string? cookie, string body)
        => await app.Send(HttpMethod.Post, Url, body: body, configure: request =>
        {
            if (cookie is not null)
                request.Headers.TryAddWithoutValidation("Cookie", cookie);
            // Every test comes from an address of its own, so the email limit per address does not decide the result
            request.Headers.Add("X-Forwarded-For", $"10.88.{Random.Shared.Next(250)}.{Random.Shared.Next(1, 250)}");
        });

    [Fact]
    public async Task Anonymous_CannotRegisterAClub()
    {
        var name = $"Anonymous {Guid.NewGuid():N}";

        var response = await Register(null, Body(name));

        response.Status.Should().Be(HttpStatusCode.Unauthorized);
        (await ClubExists(name)).Should().BeFalse();
    }

    [Fact]
    public async Task UserWithUnconfirmedEmail_CannotRegisterAClub()
    {
        var user = await app.NewAdmin(app.ClubA);
        var cookie = await app.SignInAgain(user);
        await Backdate(user);
        await app.Db(context => context.Users.Where(u => u.Id == user.UserId).ExecuteUpdateAsync(u => u.SetProperty(x => x.EmailConfirmed, false)));
        var name = $"Unconfirmed {Guid.NewGuid():N}";

        var response = await Register(cookie, Body(name));

        response.Status.Should().Be(HttpStatusCode.PreconditionFailed);
        response.Body.Should().Contain(nameof(RegisterClub.ErrorCode.ClubRegistrationEmailNotConfirmed));
        (await ClubExists(name)).Should().BeFalse();
    }

    [Fact]
    public async Task UserWhoBecameAdminThisWeek_CannotRegisterAnotherClub()
    {
        var user = await app.NewAdmin(app.ClubA);
        var cookie = await app.SignInAgain(user);
        var name = $"Too soon {Guid.NewGuid():N}";

        var response = await Register(cookie, Body(name));

        response.Status.Should().Be(HttpStatusCode.PreconditionFailed);
        response.Body.Should().Contain(nameof(RegisterClub.ErrorCode.ClubRegistrationTooSoon));
        (await ClubExists(name)).Should().BeFalse();
    }

    [Fact]
    public async Task NullValues_AreRefusedAndNotAServerError()
    {
        var user = await app.NewAdmin(app.ClubA);
        var cookie = await app.SignInAgain(user);
        await Backdate(user);
        var name = $"Nulls {Guid.NewGuid():N}";
        var body = Body(name).Replace("\"timeZoneId\":\"Europe/Vienna\"", "\"timeZoneId\":null");

        var response = await Register(cookie, body);

        response.Status.Should().NotBe(HttpStatusCode.InternalServerError);
        response.Status.Should().BeOneOf(HttpStatusCode.BadRequest, HttpStatusCode.PreconditionFailed);
        (await ClubExists(name)).Should().BeFalse();
    }

    [Fact]
    public async Task Registration_CreatesAClubOfTheUserAndLeavesTheOtherClubsAlone()
    {
        var user = await app.NewAdmin(app.ClubA);
        var cookie = await app.SignInAgain(user);
        await Backdate(user);
        var beforeA = await app.Fingerprint(app.ClubA);
        var beforeB = await app.Fingerprint(app.ClubB);
        var name = $"Registered {Guid.NewGuid():N}";

        var response = await Register(cookie, Body(name));

        response.Status.Should().Be(HttpStatusCode.OK);
        var clubId = int.Parse(response.Body);
        (await app.Db(context => context.ClubMembers.IgnoreQueryFilters()
                .AnyAsync(m => m.ClubId == clubId && m.UserId == user.UserId && m.UserRoles.Contains(Domain.Members.MemberRole.Admin))))
            .Should().BeTrue();
        (await app.Fingerprint(app.ClubA)).Should().Be(beforeA);
        (await app.Fingerprint(app.ClubB)).Should().Be(beforeB);
    }

    /// <summary>The new admin of club A became admin more than a week ago, so the weekly limit does not apply.</summary>
    private Task Backdate(SeededUser user) => app.Db(context => context.Database.ExecuteSqlAsync(
        $"""UPDATE "Members" SET "Metadata_Created" = NOW() - INTERVAL '8 days' WHERE "Id" = {user.MemberId}"""));

    private Task<bool> ClubExists(string name) => app.Db(context => context.Clubs.IgnoreQueryFilters().AnyAsync(c => c.Name == name));
}

using System.Net;
using Bookennis.Api.Business.WhatsNew;
using Bookennis.Domain.WhatsNew;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Bookennis.Api.Tests.Security;

/// <summary>
/// "What's new": every signed-in user reads the published release notes, nobody reads a draft, and only the platform administrator
/// edits, publishes and announces them (<see cref="PublishProductRelease"/>). A club API key reaches none of it.
/// </summary>
[Collection(ApiSecurityTestGroup.Name)]
public class WhatsNewSecurityTests(ApiSecurityFixture app)
{
    private const string EntryBody = """{"titleEn":"Changed","textEn":"Changed","titleDe":"Geändert","textDe":"Geändert","isHighlight":false,"isIncluded":true}""";
    private const string PublishBody = """{"sendEmail":true,"push":"Members"}""";

    private Task<ApiResponse> Send(HttpMethod method, string url, string? cookie, string? body = null)
        => app.Send(method, url, body: body, configure: request =>
        {
            if (cookie is not null)
                request.Headers.TryAddWithoutValidation("Cookie", cookie);
        });

    /// <summary>A draft with a text nobody but the operator may read.</summary>
    private async Task<(int ReleaseId, int EntryId, string Secret)> NewDraft()
    {
        var secret = $"Draft-{Guid.NewGuid():N}";
        return await app.Db(async context =>
        {
            var release = new ProductRelease($"9.{Random.Shared.Next(1, 1_000_000)}.0", null);
            release.Entries.Add(new ProductReleaseEntry($"security-{Guid.NewGuid():N}",
                new ProductReleaseEntryContent(ProductReleaseAudience.Members, null, null, null, false, 0, secret, "Text", secret, "Text")));
            context.ProductReleases.Add(release);
            await context.SaveChangesAsync();
            return (release.Id, release.Entries[0].Id, secret);
        });
    }

    [Fact]
    public async Task Members_ReadPublishedReleases_ButNeverADraft()
    {
        var draft = await NewDraft();
        var published = await NewDraft();
        await app.Db(async context =>
        {
            (await context.ProductReleases.Include(r => r.Entries).SingleAsync(r => r.Id == published.ReleaseId)).Publish(null, DateTimeOffset.UtcNow);
            await context.SaveChangesAsync();
        });

        foreach (var cookie in new[] { await app.Login(app.MemberOfA), await app.Login(app.TreasurerOfA), await app.Login(app.ClubB.Admin) })
        {
            var response = await Send(HttpMethod.Get, "/api/WhatsNew", cookie);

            response.Status.Should().Be(HttpStatusCode.OK);
            response.Body.Should().Contain(published.Secret).And.NotContain(draft.Secret);
        }
    }

    [Fact]
    public async Task WhatsNew_NeedsASession_AndIsNotForApiKeys()
    {
        var key = await app.NewKey(app.ClubA);

        (await Send(HttpMethod.Get, "/api/WhatsNew", null)).Status.Should().Be(HttpStatusCode.Unauthorized);
        (await Send(HttpMethod.Post, "/api/WhatsNew/Seen", null)).Status.Should().Be(HttpStatusCode.Unauthorized);
        var withKey = await app.Send(HttpMethod.Get, "/api/WhatsNew", key.Bearer);
        withKey.Status.Should().BeOneOf(HttpStatusCode.Unauthorized, HttpStatusCode.Forbidden);
        withKey.RanAsKey.Should().BeFalse();
    }

    [Fact]
    public async Task MarkSeen_OnlyChangesTheOwnAccount()
    {
        var other = await app.Db(context => context.Users.Where(u => u.Id == app.OtherMemberOfA.UserId).Select(u => u.WhatsNewSeenAt).SingleAsync());

        var response = await Send(HttpMethod.Post, "/api/WhatsNew/Seen?until=" + Uri.EscapeDataString(DateTimeOffset.UtcNow.ToString("O")), await app.Login(app.MemberOfA));

        response.Status.Should().Be(HttpStatusCode.OK);
        (await app.Db(context => context.Users.Where(u => u.Id == app.MemberOfA.UserId).Select(u => u.WhatsNewSeenAt).SingleAsync())).Should().NotBeNull();
        (await app.Db(context => context.Users.Where(u => u.Id == app.OtherMemberOfA.UserId).Select(u => u.WhatsNewSeenAt).SingleAsync())).Should().Be(other);
    }

    [Fact]
    public async Task OnlyThePlatformAdministrator_ReadsEditsAndPublishesReleases()
    {
        var draft = await NewDraft();
        var key = await app.NewKey(app.ClubA);
        (HttpMethod Method, string Url, string? Body)[] calls =
        [
            (HttpMethod.Get, "/api/Admin/Releases", null),
            (HttpMethod.Put, $"/api/Admin/Releases/{draft.ReleaseId}/Entries/{draft.EntryId}", EntryBody),
            (HttpMethod.Post, $"/api/Admin/Releases/{draft.ReleaseId}/Publish", PublishBody),
            (HttpMethod.Post, $"/api/Admin/Releases/{draft.ReleaseId}/Unpublish", null),
            (HttpMethod.Post, $"/api/Admin/Releases/{draft.ReleaseId}/TestEmail", null),
        ];

        // Club admins, the staff and members are not the operator of the platform
        foreach (var cookie in new[] { await app.Login(app.ClubB.Admin), await app.Login(app.TreasurerOfA), await app.Login(app.MemberOfA) })
        {
            foreach (var (method, url, body) in calls)
            {
                var response = await Send(method, url, cookie, body);
                response.Status.Should().Be(HttpStatusCode.Forbidden, $"{method} {url}");
                response.Body.Should().NotContain(draft.Secret);
            }
        }

        foreach (var (method, url, body) in calls)
        {
            (await Send(method, url, null, body)).Status.Should().Be(HttpStatusCode.Unauthorized, $"{method} {url}");
            var withKey = await app.Send(method, url, key.Bearer, body);
            withKey.Status.Should().BeOneOf([HttpStatusCode.Unauthorized, HttpStatusCode.Forbidden], $"{method} {url}");
            withKey.RanAsKey.Should().BeFalse();
        }

        (await app.Db(context => context.ProductReleases.Include(r => r.Entries).AsNoTracking().SingleAsync(r => r.Id == draft.ReleaseId)))
            .Should().BeEquivalentTo(new { IsPublished = false, EmailSentAt = (DateTimeOffset?)null, PushSentAt = (DateTimeOffset?)null }, o => o.ExcludingMissingMembers())
            .And.Match<ProductRelease>(r => r.Entries.Single().TitleEn == draft.Secret);

        // ClubA.Admin is a platform administrator
        var admin = await app.Login(app.ClubA.Admin);
        var list = await Send(HttpMethod.Get, "/api/Admin/Releases", admin);
        list.Status.Should().Be(HttpStatusCode.OK);
        list.Body.Should().Contain(draft.Secret);
        (await Send(HttpMethod.Put, $"/api/Admin/Releases/{draft.ReleaseId}/Entries/{draft.EntryId}", admin, EntryBody)).Status.Should().Be(HttpStatusCode.OK);
        // Published in the app only: the test sends no email and no push to the seeded users
        (await Send(HttpMethod.Post, $"/api/Admin/Releases/{draft.ReleaseId}/Publish", admin, """{"sendEmail":false,"push":"None"}""")).Status.Should().Be(HttpStatusCode.OK);
        var release = await app.Db(context => context.ProductReleases.Include(r => r.Entries).AsNoTracking().SingleAsync(r => r.Id == draft.ReleaseId));
        release.IsPublished.Should().BeTrue();
        release.PublishedByUserId.Should().Be(app.ClubA.Admin.UserId, "who published comes from the session, not from the request");
        release.Entries.Single().TitleEn.Should().Be("Changed");
        (await Send(HttpMethod.Post, $"/api/Admin/Releases/{draft.ReleaseId}/Unpublish", admin)).Status.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task InvalidEntry_IsRefusedAndNotAServerError()
    {
        var draft = await NewDraft();
        var admin = await app.Login(app.ClubA.Admin);

        var empty = await Send(HttpMethod.Put, $"/api/Admin/Releases/{draft.ReleaseId}/Entries/{draft.EntryId}", admin, """{"titleEn":null,"textEn":"","isIncluded":true}""");
        var unknown = await Send(HttpMethod.Post, "/api/Admin/Releases/987654321/Publish", admin, PublishBody);

        empty.Status.Should().BeOneOf(HttpStatusCode.BadRequest, HttpStatusCode.PreconditionFailed);
        unknown.Status.Should().Be(HttpStatusCode.NotFound);
    }
}

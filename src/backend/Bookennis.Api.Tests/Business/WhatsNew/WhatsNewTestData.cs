using System.Text.Json;
using Bookennis.Api.Business.WhatsNew;
using Bookennis.Api.Data;
using Bookennis.Domain.Members;
using Bookennis.Domain.User;
using Bookennis.Domain.WhatsNew;

namespace Bookennis.Api.Tests.Business.WhatsNew;

/// <summary>Release note files and releases for the tests of "What's new".</summary>
internal static class WhatsNewTestData
{
    /// <summary>The release notes of a build, as the tests need them.</summary>
    internal sealed class Source(params ReleaseNotesFile[] files) : IReleaseNotesSource
    {
        public IReadOnlyList<ReleaseNotesFile> Read() => files;
    }

    public static ReleaseNotesFile Entry(string version, string key, string audience = "members", string? title = null, int order = 0, bool highlight = false,
        string? module = null, string[]? permissions = null, string? link = null)
        => new(version, key, JsonSerializer.Serialize(new
        {
            audience,
            permissions,
            module,
            link,
            highlight,
            order,
            en = new { title = title ?? $"Title {key}", text = $"Text {key}" },
            de = new { title = $"Titel {key}", text = $"Text de {key}" },
        }, new JsonSerializerOptions { DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull }));

    public static ReleaseNotesFile Released(string version, string date) => new(version, ReleaseNotes.ReleaseFileName, $$"""{ "date": "{{date}}" }""");

    public static ProductReleaseEntryContent Content(string key, ProductReleaseAudience audience = ProductReleaseAudience.Members, bool highlight = false, int order = 0)
        => new(audience, null, null, null, highlight, order, $"Title {key}", $"Text {key}", $"Titel {key}", $"Text de {key}");

    /// <summary>A release with one entry per key; "staff:" in front of a key makes it an entry for the staff.</summary>
    public static async Task<int> AddRelease(AppDbContext context, string version, DateTimeOffset? publishedAt, params string[] keys)
    {
        var release = new ProductRelease(version, null);
        foreach (var key in keys)
        {
            release.Entries.Add(key.StartsWith("staff:", StringComparison.Ordinal)
                ? new ProductReleaseEntry(key["staff:".Length..], Content(key["staff:".Length..], ProductReleaseAudience.Staff))
                : new ProductReleaseEntry(key, Content(key)));
        }

        if (publishedAt is { } at)
            release.Publish(null, at);
        context.ProductReleases.Add(release);
        await context.SaveChangesAsync();
        return release.Id;
    }

    public static async Task<int> AddUser(AppDbContext context, string email, MemberRole[] roles, Language language = Language.German, bool emailConfirmed = true, int? clubId = null)
    {
        var user = new User(email, email, "Toni", "Tester", new DateOnly(1985, 5, 5), Gender.Male, language: language) { EmailConfirmed = emailConfirmed };
        context.Add(user);
        await context.SaveChangesAsync();
        if (roles.Length > 0)
        {
            context.ClubMembers.Add(new ClubMember(user.Id, clubId ?? TestDataSeed.ClubId, roles));
            await context.SaveChangesAsync();
        }

        return user.Id;
    }
}

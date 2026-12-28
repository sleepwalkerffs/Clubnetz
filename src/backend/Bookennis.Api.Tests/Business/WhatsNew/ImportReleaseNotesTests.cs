using Bookennis.Api.Business.WhatsNew;
using Bookennis.Api.Config;
using Bookennis.Api.Data;
using Bookennis.Domain.WhatsNew;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;
using static Bookennis.Api.Tests.Business.WhatsNew.WhatsNewTestData;

namespace Bookennis.Api.Tests.Business.WhatsNew;

public class ImportReleaseNotesTests(TestFixture fixture) : PlatformTestBase(fixture)
{
    private async Task<ImportReleaseNotes.Result> Import(ReleaseNotesFile[] files, bool autoPublish = false, bool demo = false)
    {
        ImportReleaseNotes.Result result = null!;
        await ScopedAsync(async () =>
        {
            var settings = new AppSettings { Platform = new PlatformSettings { AutoPublishReleaseNotes = autoPublish }, Demo = new DemoSettings { Enabled = demo } };
            result = await new ImportReleaseNotes.Handler(GetInstance<AppDbContext>(), new Source(files), settings, NullLogger<ImportReleaseNotes>.Instance)
                .Handle(new ImportReleaseNotes(), CancellationToken.None);
        });
        return result;
    }

    private Task<List<ProductRelease>> Releases()
        => QueryAsync(ctx => ctx.ProductReleases.Include(r => r.Entries).OrderBy(r => r.Version).AsNoTracking().ToListAsync());

    [Fact]
    public async Task Import_CreatesDrafts_ThatNobodySeesYet()
    {
        var result = await Import(
        [
            Released("2.1.0", "2026-12-27"),
            Entry("2.1.0", "team-matches", "staff", order: 10, highlight: true, module: "Accounting", permissions: ["AccountingManage"], link: "accounting/"),
            Entry("2.1.0", "club-logo", "admins", order: 20),
            Entry("unreleased", "whats-new"),
        ]);

        result.Should().BeEquivalentTo(new { Releases = 2, Entries = 3, Published = Array.Empty<string>() });
        var releases = await Releases();
        releases.Select(r => r.Version).Should().Equal("2.1.0", "unreleased");
        releases.Should().OnlyContain(r => !r.IsPublished && r.EmailSentAt == null && r.PushSentAt == null);
        releases[0].ReleasedOn.Should().Be(new DateOnly(2026, 12, 27));
        releases[1].ReleasedOn.Should().BeNull();
        releases[0].Entries.Single(e => e.Key == "team-matches").Should().BeEquivalentTo(new
        {
            Audience = ProductReleaseAudience.Staff, Permissions = "AccountingManage", Module = "Accounting", Link = "accounting", IsHighlight = true, IsIncluded = true,
            IsEdited = false, SortOrder = 10, TitleEn = "Title team-matches", TextEn = "Text team-matches", TitleDe = "Titel team-matches", TextDe = "Text de team-matches",
        }, o => o.ExcludingMissingMembers());
        releases[0].Entries.Single(e => e.Key == "club-logo").Audience.Should().Be(ProductReleaseAudience.Admins);
    }

    [Fact]
    public async Task Import_Again_ChangesNothing_AndFollowsTheFiles()
    {
        await Import([Entry("2.1.0", "a"), Entry("2.1.0", "b")]);
        var before = await Releases();

        await Import([Entry("2.1.0", "a", "staff", title: "Better title"), Entry("2.1.0", "b")]);

        var after = await Releases();
        after.Should().ContainSingle().Which.Id.Should().Be(before[0].Id);
        after[0].Entries.Should().HaveCount(2);
        after[0].Entries.Single(e => e.Key == "a").Should().BeEquivalentTo(new { TitleEn = "Better title", Audience = ProductReleaseAudience.Staff }, o => o.ExcludingMissingMembers());
    }

    [Fact]
    public async Task Import_KeepsTheTextsTheOperatorEdited_ButFollowsWhoTheEntryIsFor()
    {
        await Import([Entry("2.1.0", "a")]);
        await QueryAsync(async ctx =>
        {
            var entry = await ctx.ProductReleases.SelectMany(r => r.Entries).SingleAsync();
            entry.Edit("Mine", "My text", "Meins", "Mein Text", isHighlight: true, isIncluded: false);
            await ctx.SaveChangesAsync();
            return 0;
        });

        await Import([Entry("2.1.0", "a", "staff", title: "From the file", order: 7)]);

        (await Releases()).Single().Entries.Single().Should().BeEquivalentTo(new
        {
            TitleEn = "Mine", TextEn = "My text", TitleDe = "Meins", TextDe = "Mein Text", IsHighlight = true, IsIncluded = false, IsEdited = true,
            Audience = ProductReleaseAudience.Staff, SortOrder = 7,
        }, o => o.ExcludingMissingMembers());
    }

    [Fact]
    public async Task Import_RenamesTheUnreleasedDraft_WhenItGetsItsVersion()
    {
        await Import([Entry("unreleased", "a"), Entry("unreleased", "b")]);
        var draftId = (await Releases()).Single().Id;

        // The release: the folder was renamed, and the next change is already merged
        await Import([Released("2.2.0", "2027-01-15"), Entry("2.2.0", "a"), Entry("2.2.0", "b"), Entry("unreleased", "c")]);

        var releases = await Releases();
        releases.Select(r => r.Version).Should().Equal("2.2.0", "unreleased");
        releases[0].Id.Should().Be(draftId, "the draft keeps what the operator did with it");
        releases[0].ReleasedOn.Should().Be(new DateOnly(2027, 1, 15));
        releases[0].Entries.Select(e => e.Key).Should().BeEquivalentTo("a", "b");
        releases[1].Entries.Select(e => e.Key).Should().Equal("c");
    }

    [Fact]
    public async Task Import_APublishedUnreleasedRelease_StaysPublishedUnderItsVersion()
    {
        await Import([Entry("unreleased", "a")]);
        var publishedAt = new DateTimeOffset(2027, 1, 10, 9, 0, 0, TimeSpan.Zero);
        await QueryAsync(async ctx =>
        {
            (await ctx.ProductReleases.Include(r => r.Entries).SingleAsync()).Publish(null, publishedAt);
            await ctx.SaveChangesAsync();
            return 0;
        });

        await Import([Released("2.2.0", "2027-01-15"), Entry("2.2.0", "a")]);

        var release = (await Releases()).Single();
        release.Version.Should().Be("2.2.0");
        release.PublishedAt.Should().Be(publishedAt);
    }

    [Fact]
    public async Task Import_RemovesEntriesWithoutAFile_FromDraftsOnly()
    {
        await Import([Entry("2.1.0", "a"), Entry("2.1.0", "b"), Entry("unreleased", "c"), Entry("unreleased", "d")]);
        await QueryAsync(async ctx =>
        {
            (await ctx.ProductReleases.Include(r => r.Entries).SingleAsync(r => r.Version == "2.1.0")).Publish(null, DateTimeOffset.UtcNow);
            await ctx.SaveChangesAsync();
            return 0;
        });

        // "b" of the published release and both unreleased entries are gone from the files
        await Import([Entry("2.1.0", "a")]);

        var releases = await Releases();
        releases.Should().ContainSingle("a draft without entries is removed").Which.Version.Should().Be("2.1.0");
        releases[0].Entries.Select(e => e.Key).Should().BeEquivalentTo(["a", "b"], "what the users have seen stays");
    }

    [Fact]
    public async Task Import_MovesAnEntry_BetweenDraftsButNotOutOfAPublishedRelease()
    {
        await Import([Entry("2.1.0", "a"), Entry("2.1.0", "stays"), Entry("unreleased", "b"), Entry("unreleased", "c")]);
        await QueryAsync(async ctx =>
        {
            (await ctx.ProductReleases.Include(r => r.Entries).SingleAsync(r => r.Version == "2.1.0")).Publish(null, DateTimeOffset.UtcNow);
            await ctx.SaveChangesAsync();
            return 0;
        });

        // "a" was moved to another folder after 2.1.0 went out; "b" moves from one draft to a new one
        await Import([Entry("2.1.0", "stays"), Entry("2.3.0", "a"), Entry("2.3.0", "b"), Entry("unreleased", "c")]);

        var releases = await Releases();
        releases.Single(r => r.Version == "2.1.0").Entries.Select(e => e.Key).Should().BeEquivalentTo("a", "stays");
        releases.Single(r => r.Version == "2.3.0").Entries.Select(e => e.Key).Should().Equal("b");
        releases.Single(r => r.Version == "unreleased").Entries.Select(e => e.Key).Should().Equal("c");
    }

    [Fact]
    public async Task Import_ByAnOlderBuild_LeavesTheDraftsOfNewerVersionsAlone()
    {
        await Import([Entry("2.1.0", "a"), Entry("2.2.0", "b"), Entry("2.2.0", "c")]);
        await QueryAsync(async ctx =>
        {
            var entry = await ctx.ProductReleases.SelectMany(r => r.Entries).SingleAsync(e => e.Key == "b");
            entry.Edit("Mine", "My text", "Meins", "Mein Text", isHighlight: false, isIncluded: true);
            await ctx.SaveChangesAsync();
            return 0;
        });

        // A rollback, or the old container during a deployment: this build has never heard of 2.2.0
        await Import([Entry("2.1.0", "a")]);

        var draft = (await Releases()).Single(r => r.Version == "2.2.0");
        draft.Entries.Select(e => e.Key).Should().BeEquivalentTo("b", "c");
        draft.Entries.Single(e => e.Key == "b").TitleEn.Should().Be("Mine");
    }

    [Fact]
    public async Task Import_ANewEntryForAPublishedRelease_WaitsHiddenForTheOperator()
    {
        await Import([Entry("2.1.0", "a")], autoPublish: true);

        await Import([Entry("2.1.0", "a"), Entry("2.1.0", "late")]);

        var release = (await Releases()).Single();
        release.IsPublished.Should().BeTrue();
        release.Entries.Single(e => e.Key == "late").IsIncluded.Should().BeFalse("nothing goes live without the operator");
        release.Entries.Single(e => e.Key == "a").IsIncluded.Should().BeTrue();
    }

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public async Task Import_PublishesByItself_OnTheDemoAndWhereConfigured_WithoutEmailOrPush(bool autoPublish, bool demo)
    {
        var result = await Import([Entry("2.1.0", "a"), Entry("unreleased", "b")], autoPublish, demo);

        result.Published.Should().Equal("2.1.0");
        var releases = await Releases();
        releases.Single(r => r.Version == "2.1.0").Should().BeEquivalentTo(new { IsPublished = true, PublishedByUserId = (int?)null, EmailSentAt = (DateTimeOffset?)null, PushSentAt = (DateTimeOffset?)null },
            o => o.ExcludingMissingMembers());
        releases.Single(r => r.Version == "unreleased").IsPublished.Should().BeFalse("what is not released yet is never published by itself");

        // The next start publishes nothing a second time
        (await Import([Entry("2.1.0", "a"), Entry("unreleased", "b")], autoPublish, demo)).Published.Should().BeEmpty();
    }

    [Fact]
    public async Task Import_WithABrokenFile_ChangesNothing()
    {
        await Import([Entry("2.1.0", "a")]);

        var import = () => Import([Entry("2.1.0", "a", title: "Changed"), new ReleaseNotesFile("2.1.0", "broken", """{ "audience": "everybody" }""")]);

        (await import.Should().ThrowAsync<ReleaseNotesFormatException>()).WithMessage("*2.1.0/broken.json*audience*");
        (await Releases()).Single().Entries.Single().TitleEn.Should().Be("Title a");
    }

    [Fact]
    public async Task Import_OverTheMediator_ReadsTheSourceOfTheContainer()
    {
        // The handler as the app runs it (start of the app, reset of the demo): it must resolve, and without files it does nothing
        var result = await SendAsync(new ImportReleaseNotes());

        result.Releases.Should().Be(0);
    }
}

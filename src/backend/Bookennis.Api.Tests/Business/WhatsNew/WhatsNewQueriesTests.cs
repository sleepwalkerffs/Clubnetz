using Bookennis.Api.Business.Admin;
using Bookennis.Api.Business.WhatsNew;
using Bookennis.Domain.Exceptions;
using Fusonic.Extensions.Common.Entities;
using Bookennis.Domain.Members;
using Bookennis.Shared.Controller.Billing;
using Bookennis.Shared.Controller.Permissions;
using Bookennis.Shared.Controller.WhatsNew;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Xunit;
using static Bookennis.Api.Tests.Business.WhatsNew.WhatsNewTestData;

namespace Bookennis.Api.Tests.Business.WhatsNew;

public class WhatsNewQueriesTests(TestFixture fixture) : PlatformTestBase(fixture)
{
    private static readonly DateTimeOffset Now = DateTimeOffset.UtcNow;

    [Fact]
    public async Task WhatsNew_ShowsOnlyPublishedReleases_NewestFirst_WithoutHiddenEntries()
    {
        var (older, newer) = await QueryAsync(async ctx =>
        {
            var first = await AddRelease(ctx, "2.0.0", Now.AddDays(-30), "old");
            var second = await AddRelease(ctx, "2.1.0", Now.AddDays(-1), "shown", "hidden", "staff:for-staff");
            await AddRelease(ctx, "2.2.0", null, "draft");
            var allHidden = await AddRelease(ctx, "1.9.0", Now.AddDays(-60), "gone");
            foreach (var entry in await ctx.ProductReleases.SelectMany(r => r.Entries).Where(e => e.Key == "hidden" || e.Key == "gone").ToListAsync())
                entry.Edit(entry.TitleEn, entry.TextEn, entry.TitleDe, entry.TextDe, isHighlight: false, isIncluded: false);
            await ctx.SaveChangesAsync();
            return (first, second);
        });

        var result = await SendAsync(new GetWhatsNewReleases(TestDataSeed.UserId));

        result.Releases.Select(r => r.Id).Should().Equal(newer, older);
        result.Releases[0].Version.Should().Be("2.1.0");
        result.Releases[0].Entries.Select(e => e.Key).Should().BeEquivalentTo("shown", "for-staff");
        result.Releases[0].Entries.Single(e => e.Key == "for-staff").Audience.Should().Be(ReleaseAudience.Staff);
        result.Releases[0].Entries.Single(e => e.Key == "shown").Should().BeEquivalentTo(new
        {
            Audience = ReleaseAudience.Members, TitleEn = "Title shown", TextEn = "Text shown", TitleDe = "Titel shown", TextDe = "Text de shown", IsHighlight = false,
        }, o => o.ExcludingMissingMembers());
    }

    [Fact]
    public async Task WhatsNew_GivesRightsAndModuleOfAnEntry_AsTheSharedEnums()
    {
        await ScopedAsync(async () =>
        {
            var settings = new Bookennis.Api.Config.AppSettings { Platform = new Bookennis.Api.Config.PlatformSettings { AutoPublishReleaseNotes = true } };
            await new ImportReleaseNotes.Handler(GetInstance<Bookennis.Api.Data.AppDbContext>(),
                    new Source(Entry("2.1.0", "vat", "staff", module: "Accounting", permissions: ["AccountingRead", "AccountingManage"], link: "accounting/vat")), settings,
                    Microsoft.Extensions.Logging.Abstractions.NullLogger<ImportReleaseNotes>.Instance)
                .Handle(new ImportReleaseNotes(), CancellationToken.None);
        });

        var entry = (await SendAsync(new GetWhatsNewReleases(TestDataSeed.UserId))).Releases.Single().Entries.Single();

        entry.Permissions.Should().Equal(Permission.AccountingRead, Permission.AccountingManage);
        entry.Module.Should().Be(ClubModule.Accounting);
        entry.Link.Should().Be("accounting/vat");
    }

    [Fact]
    public async Task WhatsNew_IsUnread_UntilTheUserLooked_AndNeverForWhatCameBeforeTheyRegistered()
    {
        var registered = await QueryAsync(ctx => ctx.Users.Where(u => u.Id == TestDataSeed.UserId).Select(u => u.Metadata.Created).SingleAsync());
        var (before, after) = await QueryAsync(async ctx =>
            (await AddRelease(ctx, "2.0.0", new DateTimeOffset(DateTime.SpecifyKind(registered, DateTimeKind.Utc)).AddDays(-1), "before"),
                await AddRelease(ctx, "2.1.0", new DateTimeOffset(DateTime.SpecifyKind(registered, DateTimeKind.Utc)).AddSeconds(1), "after")));

        var first = await SendAsync(new GetWhatsNewReleases(TestDataSeed.UserId));
        await SendAsync(new MarkWhatsNewSeen(TestDataSeed.UserId));
        var seen = await SendAsync(new GetWhatsNewReleases(TestDataSeed.UserId));
        var later = await QueryAsync(ctx => AddRelease(ctx, "2.2.0", DateTimeOffset.UtcNow.AddMinutes(1), "later"));
        var third = await SendAsync(new GetWhatsNewReleases(TestDataSeed.UserId));
        var other = await SendAsync(new GetWhatsNewReleases(TestDataSeed.AdminId));

        first.Releases.Where(r => r.IsUnread).Select(r => r.Id).Should().Equal(after);
        first.Releases.Select(r => r.Id).Should().Contain(before, "old releases stay readable");
        seen.Releases.Should().OnlyContain(r => !r.IsUnread);
        third.Releases.Where(r => r.IsUnread).Select(r => r.Id).Should().Equal(later);
        other.Releases.Where(r => r.IsUnread).Select(r => r.Id).Should().BeEquivalentTo([after, later], "everybody has their own read state");
    }

    [Fact]
    public async Task MarkSeen_OnlyCoversWhatTheUserHadOnTheScreen_AndNeverMovesBack()
    {
        var (shown, publishedMeanwhile) = await QueryAsync(async ctx =>
            (await AddRelease(ctx, "2.1.0", DateTimeOffset.UtcNow.AddMinutes(-10), "shown"),
                await AddRelease(ctx, "2.2.0", DateTimeOffset.UtcNow.AddMinutes(-1), "meanwhile")));
        var shownAt = (await SendAsync(new GetWhatsNewReleases(TestDataSeed.UserId))).Releases.Single(r => r.Id == shown).PublishedAt;

        // The app sends the time as it got it, with the offset of the server's time zone
        await SendAsync(new MarkWhatsNewSeen(TestDataSeed.UserId, shownAt.ToOffset(TimeSpan.FromHours(1))));
        var afterShown = await SendAsync(new GetWhatsNewReleases(TestDataSeed.UserId));
        await SendAsync(new MarkWhatsNewSeen(TestDataSeed.UserId, DateTimeOffset.UtcNow.AddDays(1)));
        var future = await QueryAsync(ctx => ctx.Users.Where(u => u.Id == TestDataSeed.UserId).Select(u => u.WhatsNewSeenAt).SingleAsync());
        await SendAsync(new MarkWhatsNewSeen(TestDataSeed.UserId, shownAt));
        var afterOlder = await QueryAsync(ctx => ctx.Users.Where(u => u.Id == TestDataSeed.UserId).Select(u => u.WhatsNewSeenAt).SingleAsync());

        afterShown.Releases.Where(r => r.IsUnread).Select(r => r.Id).Should().Equal([publishedMeanwhile], "it was published after the page was loaded");
        future.Should().BeOnOrBefore(DateTimeOffset.UtcNow, "nobody can mark releases of the future as read");
        afterOlder.Should().Be(future, "an older page in another tab does not bring the mark back");
    }

    [Fact]
    public async Task WhatsNew_ShowsTheLastTwelveReleases()
    {
        await QueryAsync(async ctx =>
        {
            for (var i = 0; i < GetWhatsNewReleases.MaxReleases + 2; i++)
                await AddRelease(ctx, $"3.{i}.0", Now.AddDays(-i), $"entry-{i}");
            return 0;
        });

        var result = await SendAsync(new GetWhatsNewReleases(TestDataSeed.UserId));

        result.Releases.Should().HaveCount(GetWhatsNewReleases.MaxReleases);
        result.Releases[0].Version.Should().Be("3.0.0");
    }

    [Fact]
    public async Task WhatsNew_UnknownUser_IsNotFound()
    {
        var get = () => SendAsync(new GetWhatsNewReleases(987_654_321));
        var mark = () => SendAsync(new MarkWhatsNewSeen(987_654_321));

        await get.Should().ThrowAsync<EntityNotFoundException>();
        await mark.Should().ThrowAsync<EntityNotFoundException>();
    }

    [Fact]
    public async Task AdminList_ShowsDraftsFirst_WithEveryEntryAndWhoWouldGetTheEmail()
    {
        var (draft, unreleased, published) = await QueryAsync(async ctx =>
        {
            var publishedId = await AddRelease(ctx, "2.0.0", Now.AddDays(-3), "old", "old-hidden");
            var draftId = await AddRelease(ctx, "2.1.0", null, "b", "a");
            var unreleasedId = await AddRelease(ctx, "unreleased", null, "next");
            var release = await ctx.ProductReleases.Include(r => r.Entries).SingleAsync(r => r.Id == publishedId);
            var hidden = release.Entries.Single(e => e.Key == "old-hidden");
            hidden.Edit(hidden.TitleEn, hidden.TextEn, hidden.TitleDe, hidden.TextDe, isHighlight: false, isIncluded: false);
            release.MarkEmailSent(7, Now.AddDays(-3));
            await ctx.SaveChangesAsync();
            await AddUser(ctx, "admin@whatsnew.test", [MemberRole.Admin]);
            await AddUser(ctx, "member@whatsnew.test", [MemberRole.User]);
            return (draftId, unreleasedId, publishedId);
        });
        var expectedRecipients = await QueryAsync(async ctx => (await ProductReleaseRecipients.ForEmail(ctx, CancellationToken.None)).Count);

        var list = await SendAsync(new GetAdminProductReleases());

        list.Releases.Select(r => r.Id).Should().Equal(draft, unreleased, published);
        list.Releases[0].Entries.Select(e => e.Key).Should().Equal("a", "b");
        list.Releases[0].PublishedAt.Should().BeNull();
        var old = list.Releases[2];
        old.Should().BeEquivalentTo(new { Version = "2.0.0", EmailRecipientCount = 7, PushSentAt = (DateTimeOffset?)null }, o => o.ExcludingMissingMembers());
        old.EmailSentAt.Should().NotBeNull();
        old.Entries.Should().HaveCount(2, "the operator also sees what is switched off");
        old.Entries.Single(e => e.Key == "old-hidden").Should().BeEquivalentTo(new { IsIncluded = false, IsEdited = true }, o => o.ExcludingMissingMembers());
        list.EmailRecipientCount.Should().Be(expectedRecipients).And.BeGreaterThan(0);
        list.PublishesAutomatically.Should().BeFalse();
    }

    [Fact]
    public async Task AdminOverview_NamesTheReleasesThatWaitForPublishing()
    {
        await QueryAsync(async ctx =>
        {
            await AddRelease(ctx, "2.0.0", Now.AddDays(-3), "old");
            await AddRelease(ctx, "2.1.0", null, "a");
            var emptyDraft = await AddRelease(ctx, "2.2.0", null, "hidden");
            var entry = await ctx.ProductReleases.Where(r => r.Id == emptyDraft).SelectMany(r => r.Entries).SingleAsync();
            entry.Edit(entry.TitleEn, entry.TextEn, entry.TitleDe, entry.TextDe, isHighlight: false, isIncluded: false);
            await ctx.SaveChangesAsync();
            return 0;
        });

        var overview = await SendAsync(new GetAdminOverview());

        overview.UnpublishedReleases.Should().Equal("2.1.0");
    }
}

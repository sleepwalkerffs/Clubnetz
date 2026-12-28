using Bookennis.Api.Business.WhatsNew;
using Bookennis.Api.Config;
using Bookennis.Api.Data;
using Bookennis.Domain.Exceptions;
using Fusonic.Extensions.Common.Entities;
using Bookennis.Domain.Members;
using Bookennis.Domain.Notifications;
using Bookennis.Domain.User;
using Bookennis.Domain.WhatsNew;
using Bookennis.Shared.Controller.WhatsNew;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using NSubstitute;
using Xunit;
using static Bookennis.Api.Tests.Business.WhatsNew.WhatsNewTestData;

namespace Bookennis.Api.Tests.Business.WhatsNew;

public class PublishProductReleaseTests(TestFixture fixture) : PlatformTestBase(fixture)
{
    private sealed record Sent(List<ProductReleaseEmailRecipient> Emails, List<int>? PushStaff, List<int>? PushOthers);

    /// <summary>Publishes with a notifier that only records who would be told.</summary>
    private static readonly AppSettings WithPush = new() { Push = new PushSettings { PublicKey = "public", PrivateKey = "private", Subject = "mailto:push@clubnetz.test" } };

    private async Task<Sent> Publish(int releaseId, bool sendEmail = false, ReleasePushAudience push = ReleasePushAudience.None, int userId = TestDataSeed.AdminId,
        AppSettings? settings = null)
    {
        var notifier = Substitute.For<IProductReleaseNotifier>();
        var sent = new Sent([], null, null);
        notifier.SendEmails(releaseId, Arg.Do<IReadOnlyList<ProductReleaseEmailRecipient>>(sent.Emails.AddRange), Arg.Any<CancellationToken>()).Returns(Task.CompletedTask);
        notifier.SendPush(Arg.Any<ProductRelease>(), Arg.Any<IReadOnlyCollection<int>>(), Arg.Any<IReadOnlyCollection<int>>(), Arg.Any<CancellationToken>())
            .Returns(Task.CompletedTask)
            .AndDoes(call => sent = sent with { PushStaff = [.. call.ArgAt<IReadOnlyCollection<int>>(1)], PushOthers = [.. call.ArgAt<IReadOnlyCollection<int>>(2)] });

        await ScopedAsync(async () =>
            await new PublishProductRelease.Handler(GetInstance<AppDbContext>(), notifier, settings ?? WithPush).Handle(new PublishProductRelease(releaseId, userId, sendEmail, push), CancellationToken.None));
        return sent;
    }

    private Task<ProductRelease> Release(int id) => QueryAsync(ctx => ctx.ProductReleases.Include(r => r.Entries).AsNoTracking().SingleAsync(r => r.Id == id));

    private Task<int> Draft(params string[] keys) => QueryAsync(ctx => AddRelease(ctx, "2.1.0", null, keys.Length == 0 ? ["a"] : keys));

    [Fact]
    public async Task Publish_ShowsTheReleaseInTheApp_AndTellsNobodyUnasked()
    {
        var id = await Draft();
        await QueryAsync(ctx => AddUser(ctx, "admin.of.club@test.com", [MemberRole.Admin]));

        var sent = await Publish(id);

        var release = await Release(id);
        release.PublishedAt.Should().BeCloseTo(DateTimeOffset.UtcNow, TimeSpan.FromMinutes(1));
        release.PublishedByUserId.Should().Be(TestDataSeed.AdminId);
        release.EmailSentAt.Should().BeNull();
        release.PushSentAt.Should().BeNull();
        sent.Should().BeEquivalentTo(new Sent([], null, null));
    }

    [Fact]
    public async Task Publish_WithEmail_GoesToThePeopleWhoRunAClub_EachAddressOnce()
    {
        var id = await Draft();
        var staff = await QueryAsync(async ctx => new[]
        {
            await AddUser(ctx, "admin@whatsnew.test", [MemberRole.Admin, MemberRole.User], Language.English),
            await AddUser(ctx, "treasurer@whatsnew.test", [MemberRole.Treasurer]),
            await AddUser(ctx, "trainer@whatsnew.test", [MemberRole.Trainer]),
            await AddUser(ctx, "auditor@whatsnew.test", [MemberRole.Auditor]),
        });
        await QueryAsync(async ctx =>
        {
            await AddUser(ctx, "member@whatsnew.test", [MemberRole.User]);
            await AddUser(ctx, "host@whatsnew.test", [MemberRole.ClubhouseHost]);
            await AddUser(ctx, "guest@whatsnew.test", [MemberRole.Guest]);
            await AddUser(ctx, "noclub@whatsnew.test", []);
            await AddUser(ctx, "unconfirmed@whatsnew.test", [MemberRole.Admin], emailConfirmed: false);
            var blocked = await ctx.Users.SingleAsync(u => u.Id == ctx.ClubMembers.IgnoreQueryFilters().Single(m => m.Id == TestDataSeed.Member2Id).UserId);
            var optedOut = await AddUser(ctx, "quiet@whatsnew.test", [MemberRole.Maintainer]);
            ctx.NotificationPreferences.Add(new NotificationPreference(optedOut, NotificationType.ProductUpdate, push: true, email: false));
            var blockedId = await AddUser(ctx, "blocked@whatsnew.test", [MemberRole.Admin]);
            (await ctx.Users.SingleAsync(u => u.Id == blockedId)).Block();
            await ctx.SaveChangesAsync();
            return blocked.Id;
        });

        var sent = await Publish(id, sendEmail: true);

        var mine = sent.Emails.Where(r => r.Email.EndsWith("@whatsnew.test", StringComparison.Ordinal)).ToList();
        mine.Select(r => r.UserId).Should().BeEquivalentTo(staff);
        mine.Single(r => r.Email == "admin@whatsnew.test").Language.Should().Be(Language.English);
        sent.Emails.Select(r => r.Email).Should().OnlyHaveUniqueItems();
        var release = await Release(id);
        release.EmailSentAt.Should().NotBeNull();
        release.EmailRecipientCount.Should().Be(sent.Emails.Count);
        sent.PushStaff.Should().BeNull("push was not asked for");
    }

    [Fact]
    public async Task Publish_WithEmail_LeavesOutDeactivatedClubs()
    {
        var id = await Draft();
        await QueryAsync(ctx => AddUser(ctx, "admin@whatsnew.test", [MemberRole.Admin]));
        await QueryAsync(async ctx =>
        {
            (await ctx.Clubs.IgnoreQueryFilters().SingleAsync(c => c.Id == TestDataSeed.ClubId)).Deactivate();
            await ctx.SaveChangesAsync();
            return 0;
        });

        var sent = await Publish(id, sendEmail: true);

        sent.Emails.Should().BeEmpty();
        var release = await Release(id);
        release.IsPublished.Should().BeTrue();
        release.EmailSentAt.Should().BeNull("nobody was written to, so the one email of the release is still there");
    }

    [Fact]
    public async Task Publish_SendsEmailAndPushOnlyOncePerRelease()
    {
        var id = await Draft();
        await QueryAsync(ctx => AddUser(ctx, "admin@whatsnew.test", [MemberRole.Admin]));

        var first = await Publish(id, sendEmail: true, push: ReleasePushAudience.Staff);
        var firstState = await Release(id);
        var again = () => Publish(id, sendEmail: true, push: ReleasePushAudience.Members);

        first.Emails.Should().NotBeEmpty();
        first.PushStaff.Should().NotBeNull();
        (await again.Should().ThrowAsync<PreconditionException>()).Which.ErrorCode.Should().Be(nameof(ProductRelease.ErrorCode.ProductReleaseAlreadyPublished));
        (await Release(id)).Should().BeEquivalentTo(firstState, o => o.Excluding(r => r.Entries));
    }

    [Fact]
    public async Task Publish_APublishedRelease_SendsWhatWasNotSentYet()
    {
        var id = await Draft();
        var admin = await QueryAsync(ctx => AddUser(ctx, "admin@whatsnew.test", [MemberRole.Admin]));
        await Publish(id);
        var publishedAt = (await Release(id)).PublishedAt;

        var email = await Publish(id, sendEmail: true, userId: admin);
        var push = await Publish(id, sendEmail: true, push: ReleasePushAudience.Staff);

        email.Emails.Should().Contain(r => r.UserId == admin);
        email.PushStaff.Should().BeNull();
        push.Emails.Should().BeEmpty("the email went out with the call before");
        push.PushStaff.Should().Contain(admin);
        push.PushOthers.Should().BeEmpty("only the staff were asked for");
        var release = await Release(id);
        release.PublishedAt.Should().Be(publishedAt, "the users keep their read state");
        release.PublishedByUserId.Should().Be(TestDataSeed.AdminId);
    }

    [Fact]
    public async Task Publish_PushToMembers_TakesEveryAccountOfActiveClubs_AChildCountsAsItsParent()
    {
        var id = await Draft();
        var (staff, member, parent) = await QueryAsync(async ctx =>
        {
            var staffId = await AddUser(ctx, "admin@whatsnew.test", [MemberRole.Admin]);
            var memberId = await AddUser(ctx, "member@whatsnew.test", [MemberRole.User]);
            var parentId = await AddUser(ctx, "parent@whatsnew.test", []);
            var child = new User("Kim", "Kind", new DateOnly(2016, 1, 1), Gender.Female, parentId);
            ctx.Add(child);
            await ctx.SaveChangesAsync();
            ctx.ClubMembers.Add(new ClubMember(child.Id, TestDataSeed.ClubId, [MemberRole.User]));
            await ctx.SaveChangesAsync();
            return (staffId, memberId, parentId);
        });

        var sent = await Publish(id, push: ReleasePushAudience.Members);

        sent.PushStaff.Should().Contain(staff).And.NotContain([member, parent]);
        sent.PushOthers.Should().Contain([staff, member, parent]).And.OnlyHaveUniqueItems();
        (await Release(id)).PushSentAt.Should().NotBeNull();
        sent.Emails.Should().BeEmpty();
    }

    [Fact]
    public async Task Publish_WithoutPushKeys_DoesNotUseUpThePush()
    {
        var id = await Draft();

        var sent = await Publish(id, push: ReleasePushAudience.Members, settings: new AppSettings());

        sent.PushStaff.Should().BeNull();
        var release = await Release(id);
        release.IsPublished.Should().BeTrue();
        release.PushSentAt.Should().BeNull();
    }

    [Fact]
    public async Task Publish_NeedsAnEntryToShow()
    {
        var id = await Draft();
        await QueryAsync(async ctx =>
        {
            var entry = await ctx.ProductReleases.SelectMany(r => r.Entries).SingleAsync();
            entry.Edit(entry.TitleEn, entry.TextEn, entry.TitleDe, entry.TextDe, isHighlight: false, isIncluded: false);
            await ctx.SaveChangesAsync();
            return 0;
        });

        var publish = () => Publish(id, sendEmail: true);

        (await publish.Should().ThrowAsync<PreconditionException>()).Which.ErrorCode.Should().Be(nameof(ProductRelease.ErrorCode.ProductReleaseHasNoEntries));
        (await Release(id)).Should().BeEquivalentTo(new { IsPublished = false, EmailSentAt = (DateTimeOffset?)null }, o => o.ExcludingMissingMembers());
    }

    [Fact]
    public async Task Publish_UnknownRelease_IsNotFound()
    {
        var publish = () => SendAsync(new PublishProductRelease(987_654, TestDataSeed.AdminId, false, ReleasePushAudience.None));

        await publish.Should().ThrowAsync<EntityNotFoundException>();
    }

    [Fact]
    public async Task Unpublish_HidesTheRelease_AndKeepsWhatWasSent()
    {
        var id = await Draft();
        await QueryAsync(ctx => AddUser(ctx, "admin@whatsnew.test", [MemberRole.Admin]));
        await Publish(id, sendEmail: true);

        await SendAsync(new UnpublishProductRelease(id));

        var release = await Release(id);
        release.IsPublished.Should().BeFalse();
        release.EmailSentAt.Should().NotBeNull();
        (await SendAsync(new GetWhatsNewReleases(TestDataSeed.UserId))).Releases.Should().BeEmpty();

        // Published again: in the app, but the email is not sent a second time
        var again = await Publish(id, sendEmail: true);
        again.Emails.Should().BeEmpty();
        (await Release(id)).IsPublished.Should().BeTrue();

        var draft = await Draft2();
        var unpublishDraft = () => SendAsync(new UnpublishProductRelease(draft));
        (await unpublishDraft.Should().ThrowAsync<PreconditionException>()).Which.ErrorCode.Should().Be(nameof(ProductRelease.ErrorCode.ProductReleaseNotPublished));
    }

    private Task<int> Draft2() => QueryAsync(ctx => AddRelease(ctx, "2.2.0", null, "z"));

    [Fact]
    public async Task UpdateEntry_RewritesTheEntry_AndMarksItAsEdited()
    {
        var id = await Draft("a", "b");
        var entryId = (await Release(id)).Entries.Single(e => e.Key == "a").Id;

        await SendAsync(new UpdateProductReleaseEntry(id, entryId, new UpdateReleaseEntryModel
        {
            TitleEn = " New title ", TextEn = "New text", TitleDe = "Neuer Titel", TextDe = "Neuer Text", IsHighlight = true, IsIncluded = false,
        }));

        (await Release(id)).Entries.Single(e => e.Key == "a").Should().BeEquivalentTo(new
        {
            TitleEn = "New title", TextEn = "New text", TitleDe = "Neuer Titel", TextDe = "Neuer Text", IsHighlight = true, IsIncluded = false, IsEdited = true,
        }, o => o.ExcludingMissingMembers());
    }

    [Fact]
    public async Task UpdateEntry_RefusesEmptyOrTooLongTexts_AndAnEmptyPublishedRelease()
    {
        var id = await Draft("a");
        var entryId = (await Release(id)).Entries.Single().Id;
        UpdateReleaseEntryModel Model(string titleEn = "T", bool isIncluded = true)
            => new() { TitleEn = titleEn, TextEn = "X", TitleDe = "T", TextDe = "X", IsIncluded = isIncluded };

        var empty = () => SendAsync(new UpdateProductReleaseEntry(id, entryId, Model(titleEn: " ")));
        var tooLong = () => SendAsync(new UpdateProductReleaseEntry(id, entryId, Model(titleEn: new string('x', ReleaseEntryLimits.MaxTitleLength + 1))));
        var otherRelease = () => SendAsync(new UpdateProductReleaseEntry(id + 1000, entryId, Model()));

        (await empty.Should().ThrowAsync<PreconditionException>()).Which.ErrorCode.Should().Be(nameof(ProductRelease.ErrorCode.ProductReleaseEntryInvalid));
        (await tooLong.Should().ThrowAsync<PreconditionException>()).Which.ErrorCode.Should().Be(nameof(ProductRelease.ErrorCode.ProductReleaseEntryInvalid));
        await otherRelease.Should().ThrowAsync<EntityNotFoundException>();

        // A draft may be emptied (it just can't be published then), a published release may not
        await SendAsync(new UpdateProductReleaseEntry(id, entryId, Model(isIncluded: false)));
        await SendAsync(new UpdateProductReleaseEntry(id, entryId, Model()));
        await Publish(id);
        var hideLast = () => SendAsync(new UpdateProductReleaseEntry(id, entryId, Model(isIncluded: false)));
        (await hideLast.Should().ThrowAsync<PreconditionException>()).Which.ErrorCode.Should().Be(nameof(ProductRelease.ErrorCode.ProductReleaseHasNoEntries));
    }

    [Fact]
    public async Task TestEmail_GoesOnlyToTheAdministratorWhoAsks_AlsoForADraft()
    {
        var id = await Draft();
        var notifier = Substitute.For<IProductReleaseNotifier>();
        var admin = await QueryAsync(ctx => AddUser(ctx, " Operator@WhatsNew.test ", [], Language.English));

        await ScopedAsync(async () =>
            await new SendProductReleaseTestEmail.Handler(GetInstance<AppDbContext>(), notifier).Handle(new SendProductReleaseTestEmail(id, admin), CancellationToken.None));

        await notifier.Received(1).SendTestEmails(id, Arg.Is<ProductReleaseEmailRecipient>(r => r.UserId == admin && r.Email == "operator@whatsnew.test"), Arg.Any<CancellationToken>());
        await notifier.DidNotReceiveWithAnyArgs().SendEmails(default, default!, default);
        (await Release(id)).Should().BeEquivalentTo(new { IsPublished = false, EmailSentAt = (DateTimeOffset?)null }, o => o.ExcludingMissingMembers());
    }
}

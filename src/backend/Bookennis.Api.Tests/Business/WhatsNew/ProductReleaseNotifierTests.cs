using System.Globalization;
using Bookennis.Api.Business.Push;
using Bookennis.Api.Business.WhatsNew;
using Bookennis.Api.Config;
using Bookennis.Api.Data;
using Bookennis.Domain.Members;
using Bookennis.Domain.Notifications;
using Bookennis.Domain.User;
using Bookennis.Domain.WhatsNew;
using FluentAssertions;
using Fusonic.Extensions.Email;
using Fusonic.Extensions.Mediator;
using Microsoft.EntityFrameworkCore;
using NSubstitute;
using Xunit;
using static Bookennis.Api.Tests.Business.WhatsNew.WhatsNewTestData;

namespace Bookennis.Api.Tests.Business.WhatsNew;

public class ProductReleaseNotifierTests(TestFixture fixture) : PlatformTestBase(fixture)
{
    private static ProductReleaseEmailRecipient Recipient(Language language, string firstName = "Toni", string email = "toni@whatsnew.test")
        => new(1, email, firstName, "Tester", language);

    private static ProductRelease Release(string version = "2.1.0")
    {
        var release = new ProductRelease(version, null);
        release.Entries.Add(new ProductReleaseEntry("second", Content("second", ProductReleaseAudience.Staff, order: 20)));
        release.Entries.Add(new ProductReleaseEntry("first", Content("first", order: 10)));
        var hidden = new ProductReleaseEntry("hidden", Content("hidden", order: 5));
        hidden.Edit("Hidden", "Hidden", "Versteckt", "Versteckt", isHighlight: false, isIncluded: false);
        release.Entries.Add(hidden);
        return release;
    }

    private async Task<List<SendEmail>> SendBatch(int releaseId, bool isTest, params ProductReleaseEmailRecipient[] recipients)
    {
        var mediator = Substitute.For<IMediator>();
        await ScopedAsync(async () =>
            await new SendProductReleaseEmailBatch.Handler(GetInstance<AppDbContext>(), mediator, new AppSettings { AppUrl = "https://app.clubnetz.test/" })
                .Handle(new SendProductReleaseEmailBatch(releaseId, recipients, isTest), CancellationToken.None));
        return mediator.ReceivedCalls().Select(call => call.GetArguments()[0]).OfType<SendEmail>().ToList();
    }

    [Fact]
    public void Email_IsInTheLanguageOfTheRecipient_WithTheEntriesInOrder()
    {
        var (subject, german) = ProductReleaseEmail.Build(Release(), Recipient(Language.German), "https://app.clubnetz.test");
        var (englishSubject, english) = ProductReleaseEmail.Build(Release(), Recipient(Language.English, firstName: " "), "https://app.clubnetz.test");

        subject.Should().Contain("2.1.0");
        german.Title.Should().Contain("2.1.0");
        german.Greeting.Should().Contain("Toni");
        german.Items.Select(i => i.Title).Should().Equal("Titel first", "Titel second");
        german.Items.Select(i => i.Text).Should().Equal("Text de first", "Text de second");
        german.Items[0].Label.Should().NotBeNullOrWhiteSpace("the staff see what is also for their members");
        german.Items[1].Label.Should().BeNull();
        german.ButtonUrl.Should().Be("https://app.clubnetz.test/whats-new");
        german.Notes.Should().HaveCount(3, "tell your members, why you get this, how to switch it off");

        englishSubject.Should().NotBe(subject);
        english.Items.Select(i => i.Title).Should().Equal("Title first", "Title second");
        english.Greeting.Should().NotContain("{0}").And.NotBe(german.Greeting);
        english.Notes.Should().NotIntersectWith(german.Notes);
        new[] { german.Intro, german.ButtonText, english.Intro, english.ButtonText }.Should().OnlyContain(t => t.Length > 3 && !t.Contains('_'), "every text has a resource");
    }

    [Fact]
    public void Email_WithoutNewsForMembers_DoesNotAskToTellThem_AndAnUnreleasedReleaseHasNoVersion()
    {
        var release = new ProductRelease(ProductRelease.UnreleasedVersion, null);
        release.Entries.Add(new ProductReleaseEntry("staff-only", Content("staff-only", ProductReleaseAudience.Admins)));

        var (subject, model) = ProductReleaseEmail.Build(release, Recipient(Language.English), "https://app.clubnetz.test");

        model.Notes.Should().HaveCount(2);
        subject.Should().NotContain("unreleased");
        model.Title.Should().NotContain("unreleased");
    }

    [Fact]
    public async Task EmailBatch_SendsOneEmailPerRecipient_ForAPublishedRelease()
    {
        var id = await QueryAsync(ctx => AddRelease(ctx, "2.1.0", DateTimeOffset.UtcNow, "a", "staff:b"));

        var emails = await SendBatch(id, isTest: false, Recipient(Language.German), Recipient(Language.English, email: "eve@whatsnew.test"));

        emails.Select(e => e.Recipient).Should().Equal("toni@whatsnew.test", "eve@whatsnew.test");
        emails[0].Culture.TwoLetterISOLanguageName.Should().Be("de");
        emails[1].Culture.TwoLetterISOLanguageName.Should().Be("en");
        emails[0].SubjectKey.Should().Contain("2.1.0").And.NotStartWith("[Test]");
        var model = emails[1].ViewModel.Should().BeOfType<ProductUpdateEmailViewModel>().Subject;
        model.Items.Select(i => i.Title).Should().BeEquivalentTo("Title a", "Title b");
    }

    [Fact]
    public async Task EmailBatch_ForADraft_SendsOnlyTheTest()
    {
        var id = await QueryAsync(ctx => AddRelease(ctx, "2.1.0", null, "a"));

        var real = await SendBatch(id, isTest: false, Recipient(Language.German));
        var test = await SendBatch(id, isTest: true, Recipient(Language.German));
        var gone = await SendBatch(id + 1000, isTest: true, Recipient(Language.German));

        real.Should().BeEmpty("the release was taken back before the job ran");
        test.Should().ContainSingle().Which.SubjectKey.Should().StartWith("[Test] ");
        gone.Should().BeEmpty();
    }

    [Fact]
    public async Task Notifier_SendsEmailsInBatches_AndTheTestOncePerLanguage()
    {
        var mediator = Substitute.For<IMediator>();
        var recipients = Enumerable.Range(0, SendProductReleaseEmailBatch.BatchSize + 5).Select(i => Recipient(Language.German, email: $"r{i}@whatsnew.test")).ToList();

        await ScopedAsync(async () =>
        {
            var notifier = new ProductReleaseNotifier(GetInstance<AppDbContext>(), mediator, Substitute.For<IPushNotificationService>());
            await notifier.SendEmails(5, recipients, CancellationToken.None);
            await notifier.SendTestEmails(5, Recipient(Language.German), CancellationToken.None);
        });

        var batches = mediator.ReceivedCalls().Select(call => call.GetArguments()[0]).OfType<SendProductReleaseEmailBatch>().ToList();
        batches.Select(b => (b.Recipients.Length, b.IsTest)).Should().Equal((SendProductReleaseEmailBatch.BatchSize, false), (5, false), (2, true));
        batches.Should().OnlyContain(b => b.ReleaseId == 5);
        batches[2].Recipients.Select(r => r.Language).Should().Equal(Language.English, Language.German);
        batches[2].Recipients.Should().OnlyContain(r => r.Email == "toni@whatsnew.test");
    }

    [Fact]
    public async Task Push_TellsStaffEverything_AndTheOtherMembersOnlyWhatIsForThem()
    {
        var (staff, member, quiet) = await QueryAsync(async ctx =>
        {
            var staffId = await AddUser(ctx, "admin@whatsnew.test", [MemberRole.Admin], Language.English);
            var memberId = await AddUser(ctx, "member@whatsnew.test", [MemberRole.User]);
            var quietId = await AddUser(ctx, "quiet@whatsnew.test", [MemberRole.User]);
            foreach (var userId in new[] { staffId, memberId, quietId })
                ctx.PushSubscriptions.Add(new PushSubscription(userId, $"https://push.example.test/{userId}", "p256dh", "auth"));
            ctx.NotificationPreferences.Add(new NotificationPreference(quietId, NotificationType.ProductUpdate, push: false, email: true));
            await ctx.SaveChangesAsync();
            return (staffId, memberId, quietId);
        });
        var push = Substitute.For<IPushNotificationService>();
        var calls = new List<(List<PushRecipient> Recipients, PushNotification English, PushNotification German)>();
        push.Notify(default!, default!, default).ReturnsForAnyArgs(Task.CompletedTask).AndDoes(call =>
        {
            var create = call.Arg<Func<CultureInfo, PushNotification>>();
            calls.Add(([.. call.Arg<IReadOnlyCollection<PushRecipient>>()], create(CultureInfo.GetCultureInfo("en")), create(CultureInfo.GetCultureInfo("de"))));
        });
        var release = Release();

        await ScopedAsync(async () =>
            await new ProductReleaseNotifier(GetInstance<AppDbContext>(), Substitute.For<IMediator>(), push)
                .SendPush(release, [staff], [staff, member, quiet], CancellationToken.None));

        calls.Should().HaveCount(2);
        calls[0].Recipients.Select(r => r.UserId).Should().Equal(staff);
        calls[0].English.Body.Should().Be("Title first · Title second");
        calls[0].English.Title.Should().Contain("2.1.0");
        calls[0].English.Url.Should().Be("/whats-new");
        calls[1].Recipients.Select(r => r.UserId).Should().Equal([member], "staff are told once, and who switched it off is left alone");
        calls[1].German.Body.Should().Be("Titel first", "members only hear what is for members");
        calls[1].German.Title.Should().NotBe(calls[1].English.Title);
    }

    [Fact]
    public async Task Push_WithNothingForMembers_OnlyGoesToStaff()
    {
        var push = Substitute.For<IPushNotificationService>();
        var release = new ProductRelease("2.1.0", null);
        release.Entries.Add(new ProductReleaseEntry("staff-only", Content("staff-only", ProductReleaseAudience.Staff)));

        await ScopedAsync(async () =>
            await new ProductReleaseNotifier(GetInstance<AppDbContext>(), Substitute.For<IMediator>(), push)
                .SendPush(release, [TestDataSeed.AdminId], [TestDataSeed.AdminId, TestDataSeed.UserId], CancellationToken.None));

        await push.ReceivedWithAnyArgs(1).Notify(default!, default!, default);
    }

    [Fact]
    public void PushSummary_ShowsThreeTitles_HighlightsFirst()
    {
        var entries = new[] { "a", "b", "c", "d" }.Select(k => new ProductReleaseEntry(k, Content(k, highlight: k == "c"))).ToList();

        ProductReleaseTexts.Summary(entries, german: false).Should().Be("Title c · Title a · Title b …");
        ProductReleaseTexts.Summary(entries.Take(2), german: true).Should().Be("Titel a · Titel b");
    }
}

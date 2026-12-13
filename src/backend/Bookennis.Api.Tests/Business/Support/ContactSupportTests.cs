using Bookennis.Api.Business.Admin;
using Bookennis.Api.Business.Billing;
using Bookennis.Api.Business.Support;
using Bookennis.Api.Config;
using Bookennis.Api.Data;
using Bookennis.Domain.Exceptions;
using Bookennis.Domain.Members;
using Bookennis.Domain.Support;
using Bookennis.Domain.User;
using Bookennis.Shared.Controller.Admin.Support;
using FluentAssertions;
using Fusonic.Extensions.Email;
using Fusonic.Extensions.Mediator;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using Xunit;

namespace Bookennis.Api.Tests.Business.Support;

public class ContactSupportTests(TestFixture fixture) : TestBase(fixture)
{
    private const string SupportMailbox = "support@clubnetz.test";

    private async Task<int> AddMember(string email, MemberRole[] roles, Language language = Language.German, bool platformAdministrator = false)
        => await QueryAsync(async ctx =>
        {
            var user = new User(email, email, "Toni", "Trainer", new DateOnly(1985, 5, 5), Gender.Male, language: language) { EmailConfirmed = true };
            ctx.Add(user);
            await ctx.SaveChangesAsync();
            if (roles.Length > 0)
                ctx.ClubMembers.Add(new ClubMember(user.Id, TestDataSeed.ClubId, roles));
            if (platformAdministrator)
                ctx.UserRoles.Add(new IdentityUserRole<int> { UserId = user.Id, RoleId = (int)UserRoles.Administrator });
            await ctx.SaveChangesAsync();
            return user.Id;
        });

    private async Task<(int Id, List<SendEmail> Emails)> Send(ContactSupport request, string? supportEmail = SupportMailbox)
    {
        var mediator = Substitute.For<IMediator>();
        var id = 0;
        await ScopedAsync(async () =>
        {
            var settings = new AppSettings { AppUrl = GetInstance<AppSettings>().AppUrl, Platform = new PlatformSettings { SupportEmail = supportEmail } };
            id = await new ContactSupport.Handler(GetInstance<AppDbContext>(), mediator, settings, NullLogger<ContactSupport>.Instance).Handle(request, CancellationToken.None);
        });
        return (id, mediator.ReceivedCalls().Select(call => call.GetArguments()[0]).OfType<SendEmail>().ToList());
    }

    private static ContactSupport Request(int userId, string subject = "Subject", string message = "Text", SupportRequestType type = SupportRequestType.Question,
        string? page = null, string? browser = null)
        => new(userId, TestDataSeed.ClubId, type, subject, message, page, browser);

    private static BillingEmailViewModel Model(SendEmail email) => email.ViewModel.Should().BeOfType<BillingEmailViewModel>().Subject;

    [Fact]
    public async Task ContactSupport_StoresTheRequestAndSendsItWithItsContextToTheSupportMailbox()
    {
        var userId = await AddMember("toni.trainer@test.com", [MemberRole.Trainer, MemberRole.User]);
        var clubName = await QueryAsync(ctx => ctx.Clubs.IgnoreQueryFilters().Where(c => c.Id == TestDataSeed.ClubId).Select(c => c.Name).SingleAsync());

        var (id, emails) = await Send(Request(userId, "  Courts {0} missing\r\n ", "Hello,\r\n\r\nthe courts are gone.\nThanks", SupportRequestType.Problem,
            "/clubs/1/booking", "Mozilla/5.0 Test"));

        var stored = await QueryAsync(ctx => ctx.SupportRequests.IgnoreQueryFilters().SingleAsync(r => r.Id == id));
        stored.Should().BeEquivalentTo(new
        {
            ClubId = TestDataSeed.ClubId, UserId = userId, Type = SupportRequestType.Problem, Subject = "Courts {0} missing",
            Message = "Hello,\r\n\r\nthe courts are gone.\nThanks", Page = "/clubs/1/booking", Browser = "Mozilla/5.0 Test", DoneAt = (DateTime?)null,
        }, o => o.ExcludingMissingMembers());

        var email = emails.Should().ContainSingle(e => e.Recipient == SupportMailbox).Subject;
        email.ReplyTo.Should().Be("toni.trainer@test.com", "support answers the sender directly");
        email.SubjectKey.Should().Be($"[Support #{id}] {clubName}: Courts {{{{0}}}} missing", "the braces are escaped for Fusonic");
        var model = Model(email);
        model.Title.Should().Be("Courts {0} missing");
        model.Emoji.Should().Be("🛠️");
        model.Greeting.Should().Contain("Toni Trainer");
        model.Paragraphs.Should().Equal("Hello,", "the courts are gone.", "Thanks");
        model.ButtonUrl.Should().EndWith($"/admin/support?request={id}");
        model.Notes.Should().Contain($"Anfrage #{id}, Problem");
        model.Notes.Should().Contain(n => n.Contains($"(ID {TestDataSeed.ClubId})"));
        model.Notes.Should().Contain(n => n.Contains("toni.trainer@test.com") && n.Contains(userId.ToString()));
        model.Notes.Should().Contain("Rollen: Trainer, Benutzer", "the support mailbox gets German");
        model.Notes.Should().Contain(["Seite: /clubs/1/booking", "Browser: Mozilla/5.0 Test"]);
    }

    [Fact]
    public async Task ContactSupport_ConfirmsTheRequestToTheSenderInTheirLanguage()
    {
        var userId = await AddMember("english.sender@test.com", [MemberRole.Admin], Language.English);

        var (id, emails) = await Send(Request(userId, "Invoice", "Where is it?\nThanks"));

        var confirmation = emails.Should().ContainSingle(e => e.Recipient == "english.sender@test.com").Subject;
        confirmation.Culture.TwoLetterISOLanguageName.Should().Be("en");
        confirmation.ReplyTo.Should().Be(SupportMailbox, "a reply to the confirmation reaches support");
        confirmation.SubjectKey.Should().Contain($"#{id}").And.Contain("Invoice");
        var model = Model(confirmation);
        model.Paragraphs[0].Should().Contain($"#{id}").And.Contain("Invoice");
        model.Notes.Should().EndWith(["Where is it?", "Thanks"], "the sender keeps a copy of the message");
        model.ButtonUrl.Should().BeNull();
    }

    [Fact]
    public async Task ContactSupport_WithoutSupportMailbox_GoesToThePlatformAdministratorsInTheirLanguage()
    {
        var userId = await AddMember("anna.admin@test.com", [MemberRole.Admin]);
        await AddMember("platform.support@test.com", [], Language.English, platformAdministrator: true);

        var (_, emails) = await Send(Request(userId, "Invoice", "Where is it?"), supportEmail: null);

        var email = emails.Should().ContainSingle(e => e.Recipient == "platform.support@test.com").Subject;
        email.Culture.TwoLetterISOLanguageName.Should().Be("en");
        Model(email).Notes.Should().Contain(["Roles: Admin", "Page: not given", "Browser: not given"]);
        var confirmation = emails.Should().ContainSingle(e => e.Recipient == "anna.admin@test.com").Subject;
        confirmation.ReplyTo.Should().BeNull("the private address of a platform administrator is never handed out");
        Model(confirmation).Paragraphs.Should().ContainSingle("without a mailbox the confirmation doesn't ask for a reply");
    }

    [Fact]
    public async Task ContactSupport_PlatformAdministratorInSupportMode_IsNamedAsSuch()
    {
        var userId = await AddMember("pia.platform@test.com", [], platformAdministrator: true);

        var (_, emails) = await Send(Request(userId, "Test", "From support mode"));

        Model(emails.Single(e => e.Recipient == SupportMailbox)).Notes.Should().Contain("Rollen: Plattform-Admin");
    }

    [Fact]
    public async Task ContactSupport_LongPageAndBrowser_AreCutNotRefused()
    {
        var userId = await AddMember("long.context@test.com", [MemberRole.Maintainer]);

        var (id, _) = await Send(Request(userId, page: "/" + new string('p', 1000), browser: new string('b', 1000)));

        var stored = await QueryAsync(ctx => ctx.SupportRequests.IgnoreQueryFilters().SingleAsync(r => r.Id == id));
        stored.Browser.Should().Be(new string('b', SupportRequest.MaxContextLength));
        stored.Page.Should().HaveLength(SupportRequest.MaxContextLength);
    }

    [Fact]
    public async Task ContactSupport_LineBreaksInTheSubject_NeverReachTheHeader()
    {
        var userId = await AddMember("header.injection@test.com", [MemberRole.Admin]);

        var (_, emails) = await Send(Request(userId, "Help\r\nBcc: evil@x.test\nmore"));

        emails.Should().NotBeEmpty().And.OnlyContain(e => !e.SubjectKey.Contains('\r') && !e.SubjectKey.Contains('\n'));
        var email = emails.Single(e => e.Recipient == SupportMailbox);
        email.SubjectKey.Should().EndWith("Help Bcc: evil@x.test more");
        Model(email).Title.Should().Be("Help Bcc: evil@x.test more");
    }

    [Theory]
    [InlineData("", "Text", "Subject")]
    [InlineData("   ", "Text", "Subject")]
    [InlineData("Subject", "  ", "Message")]
    [InlineData(null, "Text", "Subject")]
    [InlineData("Subject", null, "Message")]
    public async Task ContactSupport_EmptySubjectOrMessage_IsRefused(string? subject, string? message, string field)
    {
        var userId = await AddMember($"empty.{field}.{subject?.Length}.{message?.Length}@test.com", [MemberRole.Admin]);

        var act = () => Send(Request(userId, subject!, message!));

        var error = (await act.Should().ThrowAsync<PreconditionException>()).Which;
        error.ErrorCode.Should().Be(nameof(ContactSupport.ErrorCode.SupportRequestInvalid));
        error.ErrorDetails.Should().Equal(field);
    }

    [Fact]
    public async Task ContactSupport_TooLongOrUnknownType_IsRefusedAndNothingIsStored()
    {
        var userId = await AddMember("too.long@test.com", [MemberRole.Admin]);

        var longSubject = () => Send(Request(userId, subject: new string('s', SupportRequest.MaxSubjectLength + 1)));
        var longMessage = () => Send(Request(userId, message: new string('m', SupportRequest.MaxMessageLength + 1)));
        var unknownType = () => Send(Request(userId, type: (SupportRequestType)42));

        (await longSubject.Should().ThrowAsync<PreconditionException>()).Which.ErrorDetails.Should().Equal("Subject");
        (await longMessage.Should().ThrowAsync<PreconditionException>()).Which.ErrorDetails.Should().Equal("Message");
        (await unknownType.Should().ThrowAsync<PreconditionException>()).Which.ErrorDetails.Should().Equal("Type");
        (await QueryAsync(ctx => ctx.SupportRequests.IgnoreQueryFilters().AnyAsync(r => r.UserId == userId))).Should().BeFalse();
    }

    [Fact]
    public async Task AdminList_ShowsOpenRequestsUntilTheyAreDoneAndAgainWhenReopened()
    {
        var userId = await AddMember("list.sender@test.com", [MemberRole.Admin]);
        var adminId = await AddMember("list.admin@test.com", [], platformAdministrator: true);
        var (id, _) = await Send(Request(userId, "Please help", "Details", SupportRequestType.Wish, "/clubs/1"));

        var open = await SendAsync(new GetAdminSupportRequests(SupportRequestFilter.Open));
        var item = open.Requests.Should().ContainSingle(r => r.Id == id).Subject;
        item.Should().BeEquivalentTo(new { Subject = "Please help", ClubId = TestDataSeed.ClubId, UserId = userId, SenderEmail = "list.sender@test.com", DoneAt = (DateTime?)null },
            o => o.ExcludingMissingMembers());
        item.Type.Should().Be(Bookennis.Shared.Controller.Support.SupportRequestType.Wish);
        open.OpenCount.Should().BeGreaterThan(0);

        await SendAsync(new SetAdminSupportRequestDone(id, adminId, true));

        (await SendAsync(new GetAdminSupportRequests(SupportRequestFilter.Open))).Requests.Should().NotContain(r => r.Id == id);
        (await SendAsync(new GetAdminSupportRequests(SupportRequestFilter.Done))).Requests.Should().Contain(r => r.Id == id);
        var detail = await SendAsync(new GetAdminSupportRequest(id));
        detail.Message.Should().Be("Details");
        detail.Page.Should().Be("/clubs/1");
        detail.DoneAt.Should().NotBeNull();
        detail.DoneByName.Should().Be("Toni Trainer");

        await SendAsync(new SetAdminSupportRequestDone(id, adminId, false));

        var reopened = await SendAsync(new GetAdminSupportRequest(id));
        reopened.DoneAt.Should().BeNull();
        reopened.DoneByName.Should().BeNull();
        (await SendAsync(new GetAdminSupportRequests(SupportRequestFilter.Open))).Requests.Should().Contain(r => r.Id == id);
    }

    [Fact]
    public async Task AdminDetail_UnknownRequest_IsNotFound()
    {
        var act = () => SendAsync(new GetAdminSupportRequest(int.MaxValue));

        await act.Should().ThrowAsync<Fusonic.Extensions.Common.Entities.EntityNotFoundException>();
    }

    [Fact]
    public async Task DeletingTheSender_DeletesTheirRequests()
    {
        var userId = await AddMember("gone.sender@test.com", [MemberRole.Admin]);
        var (id, _) = await Send(Request(userId));

        await QueryAsync(async ctx =>
        {
            var user = await ctx.Users.SingleAsync(u => u.Id == userId);
            await Bookennis.Api.Business.Users.UserDeletion.DeleteUser(ctx, user, CancellationToken.None);
            return 0;
        });

        (await QueryAsync(ctx => ctx.SupportRequests.IgnoreQueryFilters().AnyAsync(r => r.Id == id))).Should().BeFalse();
    }

    [Fact]
    public async Task DeletingTheClub_DeletesItsRequests()
    {
        var clubId = await QueryAsync(async ctx =>
        {
            var copy = new Bookennis.Domain.Clubs.Club("Short-lived club", new Bookennis.Global.Intervals.TimeOnlyInterval(new TimeOnly(8, 0), new TimeOnly(22, 0)),
                new Bookennis.Global.Intervals.TimeOnlyInterval(new TimeOnly(17, 0), new TimeOnly(20, 0)), []);
            ctx.Add(copy);
            await ctx.SaveChangesAsync();
            return copy.Id;
        });
        var userId = await AddMember("club.gone@test.com", []);
        var requestId = await QueryAsync(async ctx =>
        {
            var request = new SupportRequest(clubId, userId, SupportRequestType.Question, "Subject", "Text", null, null, null);
            ctx.Add(request);
            await ctx.SaveChangesAsync();
            return request.Id;
        });

        ClearTenantId(); // the admin panel has no club
        await SendAsync(new DeleteAdminClub(clubId));

        (await QueryAsync(ctx => ctx.SupportRequests.IgnoreQueryFilters().AnyAsync(r => r.Id == requestId))).Should().BeFalse();
    }
}

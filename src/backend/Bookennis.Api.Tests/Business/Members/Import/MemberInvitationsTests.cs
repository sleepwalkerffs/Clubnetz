using Bookennis.Api.Business.ClubEmails;
using Bookennis.Api.Business.Members.Import;
using Bookennis.Api.Config;
using Bookennis.Api.Data;
using Bookennis.Api.Infrastructure.Identity;
using Bookennis.Api.Tests.TestUtils;
using Bookennis.Domain.Clubs.EmailTemplates;
using Bookennis.Domain.Members;
using Bookennis.Domain.Members.Import;
using Bookennis.Domain.User;
using FluentAssertions;
using Fusonic.Extensions.Mediator;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using NSubstitute;
using Xunit;

namespace Bookennis.Api.Tests.Business.Members.Import;

public class MemberInvitationsTests(TestFixture fixture) : TestBase(fixture)
{
    private static readonly DateTimeOffset Now = new(2026, 12, 14, 10, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task Status_CountsImportedAdultsWithoutPassword_ByWhereTheirInvitationStands()
    {
        await AddMember("new@example.com");
        await AddMember("due@example.com", invitedAt: Now.AddDays(-2));
        await AddMember("recently@example.com", invitedAt: Now.AddHours(-3));
        await AddMember("has-password@example.com", passwordHash: "hash");
        await AddMember("added-by-hand@example.com", imported: false);
        await AddChild();

        var status = await SendAsync(new GetMemberInvitationStatus(TestDataSeed.ClubId, Now));

        // The seeded members have no password either, but they weren't imported
        status.Should().Be(new Bookennis.Shared.Controller.Members.MemberInvitationStatus(NotInvited: 1, Invited: 2, ReminderDue: 1, NextReminderAt: null));
    }

    [Fact]
    public async Task Status_WhenNobodyIsDue_SaysWhenTheNextReminderIsPossible()
    {
        await AddMember("recently@example.com", invitedAt: Now.AddHours(-3));
        await AddMember("this-morning@example.com", invitedAt: Now.AddHours(-10));
        await AddMember("enough@example.com", invitedAt: Now.AddDays(-5), times: MemberInvitations.MaxInvitations);

        var status = await SendAsync(new GetMemberInvitationStatus(TestDataSeed.ClubId, Now));

        status.Should().Be(new Bookennis.Shared.Controller.Members.MemberInvitationStatus(NotInvited: 0, Invited: 3, ReminderDue: 0, NextReminderAt: Now.AddHours(14)));
    }

    [Fact]
    public async Task Status_WhenEverybodyHadTheLastReminder_HasNoNextReminder()
    {
        await AddMember("enough@example.com", invitedAt: Now.AddDays(-5), times: MemberInvitations.MaxInvitations);

        var status = await SendAsync(new GetMemberInvitationStatus(TestDataSeed.ClubId, Now));

        status.Should().Be(new Bookennis.Shared.Controller.Members.MemberInvitationStatus(NotInvited: 0, Invited: 1, ReminderDue: 0, NextReminderAt: null));
    }

    [Fact]
    public async Task Send_NeverInvitesMembersTheImportDidNotAdd()
    {
        var (_, imported) = await AddMember("imported@example.com");
        await AddMember("added-by-hand@example.com", imported: false);
        var mediator = Substitute.For<IMediator>();

        var result = await ScopedAsync(() => new SendMemberInvitations.Handler(GetInstance<AppDbContext>(), mediator)
            .Handle(new SendMemberInvitations(TestDataSeed.ClubId, false, Now), CancellationToken.None));

        result.Sent.Should().Be(1);
        await mediator.Received(1).Send(Arg.Is<SendMemberInvitationBatch>(b => b.MemberIds.SequenceEqual(new[] { imported })), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Send_InvitesThoseNeverInvited_AndMarksThem()
    {
        var (_, notInvited) = await AddMember("new@example.com");
        var (_, invited) = await AddMember("invited@example.com", invitedAt: Now.AddDays(-2));
        await AddMember("has-password@example.com", passwordHash: "hash");
        var mediator = Substitute.For<IMediator>();

        var result = await ScopedAsync(() => new SendMemberInvitations.Handler(GetInstance<AppDbContext>(), mediator)
            .Handle(new SendMemberInvitations(TestDataSeed.ClubId, false, Now), CancellationToken.None));

        result.Sent.Should().Be(1);
        await mediator.Received(1).Send(Arg.Is<SendMemberInvitationBatch>(b => b.ClubId == TestDataSeed.ClubId && b.MemberIds.SequenceEqual(new[] { notInvited }) && b.JoinInvitationIds.Length == 0), Arg.Any<CancellationToken>());
        (await QueryAsync(ctx => ctx.ClubMembers.SingleAsync(m => m.Id == notInvited))).InvitedAt.Should().Be(Now);
        (await QueryAsync(ctx => ctx.ClubMembers.SingleAsync(m => m.Id == invited))).InvitedAt.Should().Be(Now.AddDays(-2));
    }

    [Fact]
    public async Task Send_Reminders_RemindsThoseDue_NotWithinADay_NorThoseNeverInvited()
    {
        var (_, longAgo) = await AddMember("long-ago@example.com", invitedAt: Now.AddDays(-2));
        await AddMember("recently@example.com", invitedAt: Now.AddHours(-3));
        await AddMember("never@example.com");
        var mediator = Substitute.For<IMediator>();

        var result = await ScopedAsync(() => new SendMemberInvitations.Handler(GetInstance<AppDbContext>(), mediator)
            .Handle(new SendMemberInvitations(TestDataSeed.ClubId, true, Now), CancellationToken.None));

        result.Sent.Should().Be(1);
        await mediator.Received(1).Send(Arg.Is<SendMemberInvitationBatch>(b => b.MemberIds.SequenceEqual(new[] { longAgo })), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Send_Reminders_StopAfterTheLastReminder()
    {
        var (_, twice) = await AddMember("twice@example.com", invitedAt: Now.AddDays(-5), times: MemberInvitations.MaxInvitations - 1);
        await AddMember("enough@example.com", invitedAt: Now.AddDays(-5), times: MemberInvitations.MaxInvitations);
        var mediator = Substitute.For<IMediator>();

        var result = await ScopedAsync(() => new SendMemberInvitations.Handler(GetInstance<AppDbContext>(), mediator)
            .Handle(new SendMemberInvitations(TestDataSeed.ClubId, true, Now), CancellationToken.None));

        result.Sent.Should().Be(1);
        await mediator.Received(1).Send(Arg.Is<SendMemberInvitationBatch>(b => b.MemberIds.SequenceEqual(new[] { twice })), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Batch_SendsTheClubEmail_WithALinkToSetThePassword()
    {
        var (_, memberId) = await AddMember("new@example.com");
        var (_, withPassword) = await AddMember("has-password@example.com", passwordHash: "hash");
        var userManager = IdentityTestHelper.CreateUserManager();
        userManager.GenerateUserTokenAsync(Arg.Any<User>(), InvitationTokenProvider.ProviderName, InvitationTokenProvider.Purpose).Returns("tok+en");
        var mediator = Substitute.For<IMediator>();
        var settings = new AppSettings { AppUrl = "https://my.clubnetz.app/" };

        await ScopedAsync(() => new SendMemberInvitationBatch.Handler(GetInstance<AppDbContext>(), userManager, mediator, settings)
            .Handle(new SendMemberInvitationBatch(TestDataSeed.ClubId, [memberId, withPassword], []), CancellationToken.None));

        await mediator.Received(1).Send(Arg.Any<SendClubEmail>(), Arg.Any<CancellationToken>());
        await mediator.Received(1).Send(Arg.Is<SendClubEmail>(e =>
            e.Type == ClubEmailType.MemberInvitation
            && e.Recipient == "new@example.com"
            && ((MemberInvitationEmailVariables)e.Variables).Email == "new@example.com"
            && e.Button!.Url == "https://my.clubnetz.app/account/accept-invitation?email=new@example.com&token=tok%2Ben"
            && e.Variables is MemberInvitationEmailVariables), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task JoinInvitations_AreCounted_Sent_AndLeftOutOnceThePersonJoined()
    {
        var (invitedUserId, joinedUserId) = await QueryAsync(async ctx =>
        {
            var invited = new User("invited@example.com", "invited@example.com", "Ina", "Invited", new DateOnly(1980, 1, 1), Gender.Female) { PasswordHash = "hash" };
            var joined = new User("joined@example.com", "joined@example.com", "Jo", "Joined", new DateOnly(1980, 1, 1), Gender.Male) { PasswordHash = "hash" };
            ctx.AddRange(invited, joined);
            await ctx.SaveChangesAsync();
            ctx.AddRange(new ClubJoinInvitation(TestDataSeed.ClubId, invited.Id), new ClubJoinInvitation(TestDataSeed.ClubId, joined.Id), new ClubMember(joined.Id, TestDataSeed.ClubId, [MemberRole.User]));
            await ctx.SaveChangesAsync();
            return (invited.Id, joined.Id);
        });

        var status = await SendAsync(new GetMemberInvitationStatus(TestDataSeed.ClubId, Now));
        status.NotInvited.Should().Be(1);
        status.Invited.Should().Be(0);

        var mediator = Substitute.For<IMediator>();
        var result = await ScopedAsync(() => new SendMemberInvitations.Handler(GetInstance<AppDbContext>(), mediator)
            .Handle(new SendMemberInvitations(TestDataSeed.ClubId, false, Now), CancellationToken.None));

        result.Sent.Should().Be(1);
        var invitationId = await QueryAsync(ctx => ctx.ClubJoinInvitations.Where(i => i.UserId == invitedUserId).Select(i => i.Id).SingleAsync());
        await mediator.Received(1).Send(Arg.Is<SendMemberInvitationBatch>(b => b.MemberIds.Length == 0 && b.JoinInvitationIds.SequenceEqual(new[] { invitationId })), Arg.Any<CancellationToken>());
        (await QueryAsync(ctx => ctx.ClubJoinInvitations.SingleAsync(i => i.Id == invitationId))).InvitedAt.Should().Be(Now);

        var emails = Substitute.For<IMediator>();
        var joinedInvitationId = await QueryAsync(ctx => ctx.ClubJoinInvitations.Where(i => i.UserId == joinedUserId).Select(i => i.Id).SingleAsync());
        await ScopedAsync(() => new SendMemberInvitationBatch.Handler(GetInstance<AppDbContext>(), IdentityTestHelper.CreateUserManager(), emails, new AppSettings { AppUrl = "https://my.clubnetz.app" })
            .Handle(new SendMemberInvitationBatch(TestDataSeed.ClubId, [], [invitationId, joinedInvitationId]), CancellationToken.None));

        await emails.Received(1).Send(Arg.Any<SendClubEmail>(), Arg.Any<CancellationToken>());
        await emails.Received(1).Send(Arg.Is<SendClubEmail>(e =>
            e.Type == ClubEmailType.ClubJoinInvitation
            && e.Recipient == "invited@example.com"
            && ((ClubJoinInvitationEmailVariables)e.Variables).JoinUrl == $"https://my.clubnetz.app/join-club/{TestDataSeed.ClubId}"), Arg.Any<CancellationToken>());
    }

    private Task<(int UserId, int MemberId)> AddMember(string email, DateTimeOffset? invitedAt = null, string? passwordHash = null, int times = 1, bool imported = true)
        => QueryAsync(async ctx =>
        {
            var (userId, memberId) = await MemberSeed.AddUserWithMember(ctx, email);
            var user = await ctx.Users.SingleAsync(u => u.Id == userId);
            user.PasswordHash = passwordHash;
            var member = await ctx.ClubMembers.SingleAsync(m => m.Id == memberId);
            if (imported)
                member.MarkImported();
            if (invitedAt is { } at)
            {
                for (var i = 0; i < times; i++)
                    member.MarkInvited(at);
            }
            await ctx.SaveChangesAsync();
            return (userId, memberId);
        });

    private Task AddChild()
        => QueryAsync(async ctx =>
        {
            var (parentUserId, _) = await MemberSeed.AddUserWithMember(ctx, "parent@example.com");
            (await ctx.Users.SingleAsync(u => u.Id == parentUserId)).PasswordHash = "hash";
            await ctx.SaveChangesAsync();
            await MemberSeed.AddChild(ctx, parentUserId, "Kid");
        });
}

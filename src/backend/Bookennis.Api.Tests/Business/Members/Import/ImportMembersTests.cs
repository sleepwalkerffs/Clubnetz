using Bookennis.Api.Business.Members.Import;
using Bookennis.Api.Data;
using Bookennis.Api.Tests.TestUtils;
using Bookennis.Domain.Clubs;
using Bookennis.Domain.Exceptions;
using Bookennis.Domain.Families;
using Bookennis.Domain.Members;
using Bookennis.Domain.Members.Import;
using Bookennis.Domain.User;
using Bookennis.Global.Intervals;
using Bookennis.Shared.Controller.Members;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Xunit;
using SharedGender = Bookennis.Shared.Controller.Shared.Gender;
using SharedStatus = Bookennis.Shared.Controller.Members.MemberImportRowStatus;

namespace Bookennis.Api.Tests.Business.Members.Import;

public class ImportMembersTests(TestFixture fixture) : TestBase(fixture)
{
    private static MemberImportRowModel Row(int number, string first, string last, string? email, string birthday = "1980-05-01", string? parentEmail = null, int? parentRow = null)
        => new(number, first, last, email, birthday, "w", "Main St 1", "1010", "Vienna", parentEmail, parentRow);

    private static MemberImportRequest Request(bool enroll = false, params MemberImportRowModel[] rows)
        => new([.. rows], SharedGender.Diverse, enroll, ConfirmedProcessingAllowed: true);

    [Fact]
    public async Task NewAdult_GetsAnAccountWithoutPassword_AndBecomesMember()
    {
        var result = await SendAsync(new ImportMembers(TestDataSeed.ClubId, Request(rows: Row(2, "Anna", "Berger", "Anna.Berger@Example.com"))));

        result.Should().Be(new ImportMembersResult(1, 0, false, 0));
        var user = await QueryAsync(ctx => ctx.Users.SingleAsync(u => u.Email == "Anna.Berger@Example.com"));
        user.UserName.Should().Be("Anna.Berger@Example.com");
        user.NormalizedEmail.Should().Be("ANNA.BERGER@EXAMPLE.COM");
        user.NormalizedUserName.Should().Be("ANNA.BERGER@EXAMPLE.COM");
        user.PasswordHash.Should().BeNull();
        user.EmailConfirmed.Should().BeFalse();
        user.SecurityStamp.Should().NotBeNullOrEmpty();
        user.PrivacyPolicyAcceptedAt.Should().BeNull("the member accepts it with the invitation");
        user.Birthday.Should().Be(new DateOnly(1980, 5, 1));
        user.Gender.Should().Be(Gender.Female);
        user.City.Should().Be("Vienna");
        user.Language.Should().Be(Language.German);

        (await QueryAsync(ctx => ctx.UserRoles.AnyAsync(r => r.UserId == user.Id && r.RoleId == (int)UserRoles.User))).Should().BeTrue();
        var member = await QueryAsync(ctx => ctx.ClubMembers.SingleAsync(m => m.UserId == user.Id));
        member.ClubId.Should().Be(TestDataSeed.ClubId);
        member.UserRoles.Should().Equal(MemberRole.User);
        member.InvitedAt.Should().BeNull();
    }

    [Fact]
    public async Task ExistingAccount_IsInvitedToJoin_NotAdded()
    {
        var userId = await AddAccount("existing@example.com", "Eva", "Existing");

        var preview = await SendAsync(new PreviewMemberImport(TestDataSeed.ClubId, Request(rows: Row(2, "Other", "Name", "EXISTING@example.com"))));
        var result = await SendAsync(new ImportMembers(TestDataSeed.ClubId, Request(rows: Row(2, "Other", "Name", "EXISTING@example.com"))));

        // The club is not told that the address is registered
        preview.Rows.Single().Status.Should().Be(SharedStatus.New);
        preview.Rows.Single().AccountName.Should().BeNull();
        preview.Rows.Single().Issues.Should().BeEmpty();
        result.Should().Be(new ImportMembersResult(1, 0, false, 0));

        (await QueryAsync(ctx => ctx.ClubMembers.AnyAsync(m => m.UserId == userId))).Should().BeFalse();
        var invitation = await QueryAsync(ctx => ctx.ClubJoinInvitations.SingleAsync());
        invitation.UserId.Should().Be(userId);
        invitation.ClubId.Should().Be(TestDataSeed.ClubId);
        invitation.InvitedAt.Should().BeNull("invitations are sent in a separate step");
        (await QueryAsync(ctx => ctx.Users.SingleAsync(u => u.Id == userId))).FirstName.Should().Be("Eva");

        // Importing the person again keeps the one invitation
        await SendAsync(new ImportMembers(TestDataSeed.ClubId, Request(rows: Row(2, "Other", "Name", "existing@example.com"))));
        (await QueryAsync(ctx => ctx.ClubJoinInvitations.CountAsync())).Should().Be(1);
    }

    [Fact]
    public async Task EmailThatIsTheUserNameOfAnotherAccount_GetsAnAccountWithAnotherUserName()
    {
        await QueryAsync(async ctx =>
        {
            var other = new User("taken@example.com", "other@example.com", "Otto", "Other", new DateOnly(1980, 1, 1), Gender.Male)
            {
                NormalizedUserName = "TAKEN@EXAMPLE.COM",
                NormalizedEmail = "OTHER@EXAMPLE.COM",
            };
            ctx.Add(other);
            await ctx.SaveChangesAsync();
        });

        var result = await SendAsync(new ImportMembers(TestDataSeed.ClubId, Request(rows: Row(2, "Tina", "Taken", "taken@example.com"))));

        result.Should().Be(new ImportMembersResult(1, 0, false, 0));
        var user = await QueryAsync(ctx => ctx.Users.SingleAsync(u => u.Email == "taken@example.com"));
        user.UserName.Should().StartWith("member-");
        (await QueryAsync(ctx => ctx.ClubMembers.AnyAsync(m => m.UserId == user.Id))).Should().BeTrue();
    }

    [Fact]
    public async Task ChildrenOfAnInvitedParent_WaitUntilTheParentJoined()
    {
        await AddAccount("existing@example.com", "Eva", "Existing");

        var result = await SendAsync(new ImportMembers(TestDataSeed.ClubId, Request(rows:
        [
            Row(2, "Eva", "Existing", "existing@example.com"),
            Row(3, "Lena", "Existing", "existing@example.com", "2015-03-02"),
        ])));

        // Counted as the preview planned it: that the child waits for the parent must not show the club that the address has an account
        result.Should().Be(new ImportMembersResult(1, 1, false, 0));
        (await QueryAsync(ctx => ctx.Users.AnyAsync(u => u.FirstName == "Lena"))).Should().BeFalse();
    }

    [Fact]
    public async Task MembersOfTheClub_AreNotTouched()
    {
        var userId = await AddAccount("member@example.com", "Max", "Member");
        await QueryAsync(async ctx =>
        {
            ctx.Add(new ClubMember(userId, TestDataSeed.ClubId, [MemberRole.User]));
            await ctx.SaveChangesAsync();
        });

        var act = () => SendAsync(new ImportMembers(TestDataSeed.ClubId, Request(rows: Row(2, "Max", "Member", "member@example.com"))));

        (await act.Should().ThrowAsync<PreconditionException>()).Which.ErrorCode.Should().Be(nameof(MemberImportErrorCode.MemberImportNothingToImport));
        (await QueryAsync(ctx => ctx.ClubMembers.CountAsync(m => m.UserId == userId))).Should().Be(1);
    }

    [Fact]
    public async Task Children_BelongToTheParent_AndFormAFamily()
    {
        var result = await SendAsync(new ImportMembers(TestDataSeed.ClubId, Request(rows:
        [
            Row(2, "Anna", "Berger", "family@example.com"),
            Row(3, "Lena", "Berger", "family@example.com", "2015-03-02"),
            Row(4, "Max", "Berger", null, "2017-03-02", parentEmail: "family@example.com"),
        ])));

        result.Should().Be(new ImportMembersResult(1, 2, false, 0));
        var parent = await QueryAsync(ctx => ctx.Users.SingleAsync(u => u.Email == "family@example.com"));
        var children = await QueryAsync(ctx => ctx.Users.Where(u => u.BelongsToUserId == parent.Id).OrderBy(u => u.FirstName).ToListAsync());
        children.Select(c => c.FirstName).Should().Equal("Lena", "Max");
        children.Should().OnlyContain(c => c.Email == null && c.UserName == null);

        var family = await QueryAsync(ctx => ctx.Families.SingleAsync());
        var parentMemberId = await QueryAsync(ctx => ctx.ClubMembers.Where(m => m.UserId == parent.Id).Select(m => m.Id).SingleAsync());
        var childMemberIds = await QueryAsync(ctx => ctx.ClubMembers.Where(m => children.Select(c => c.Id).Contains(m.UserId)).Select(m => m.Id).ToListAsync());
        family.Parents.Select(p => p.MemberId).Should().Equal(parentMemberId);
        family.Children.Select(c => c.MemberId).Should().BeEquivalentTo(childMemberIds);
    }

    [Fact]
    public async Task Children_OfAParentWithAFamily_JoinThatFamily()
    {
        var (parentUserId, parentMemberId) = await QueryAsync(ctx => MemberSeed.AddUserWithMember(ctx, "parent@example.com"));
        await QueryAsync(async ctx =>
        {
            var user = await ctx.Users.SingleAsync(u => u.Id == parentUserId);
            user.NormalizedEmail = "PARENT@EXAMPLE.COM";
            await ctx.SaveChangesAsync();
        });
        var (_, firstChildMemberId) = await QueryAsync(ctx => MemberSeed.AddChild(ctx, parentUserId, "Older"));
        var familyId = await QueryAsync(ctx => MemberSeed.AddFamily(ctx, [parentMemberId], [firstChildMemberId]));

        var result = await SendAsync(new ImportMembers(TestDataSeed.ClubId, Request(rows: Row(2, "Lena", "Berger", null, "2015-03-02", parentEmail: "parent@example.com"))));

        result.Should().Be(new ImportMembersResult(0, 1, false, 0));
        var family = await QueryAsync(ctx => ctx.Families.SingleAsync(f => f.Id == familyId));
        family.Children.Should().HaveCount(2);
        (await QueryAsync(ctx => ctx.Users.CountAsync(u => u.BelongsToUserId == parentUserId))).Should().Be(2);
    }

    [Fact]
    public async Task EnrollInActiveSeason_EnrollsEverybodyAdded_WithoutTheWelcomeEmail()
    {
        var seasonId = await AddActiveSeason();
        await AddAccount("existing@example.com", "Eva", "Existing");

        var result = await SendAsync(new ImportMembers(TestDataSeed.ClubId, Request(true,
            Row(2, "Anna", "Berger", "family@example.com"),
            Row(3, "Lena", "Berger", "family@example.com", "2015-03-02"),
            Row(4, "Eva", "Existing", "existing@example.com"))));

        result.Should().Be(new ImportMembersResult(2, 1, true, 0), "the result does not tell who was invited to join");
        var enrollments = await QueryAsync(ctx => ctx.MemberSeasons.Where(ms => ms.SeasonId == seasonId).ToListAsync());
        enrollments.Should().HaveCount(2);
        enrollments.Should().OnlyContain(ms => ms.MembershipOrderId == null && ms.Sports.Length == 0);
    }

    [Fact]
    public async Task EnrollInActiveSeason_WithoutActiveSeason_IsRefused()
    {
        var act = () => SendAsync(new ImportMembers(TestDataSeed.ClubId, Request(true, Row(2, "Anna", "Berger", "anna@example.com"))));

        (await act.Should().ThrowAsync<PreconditionException>()).Which.ErrorCode.Should().Be(nameof(MemberImportErrorCode.MemberImportNoActiveSeason));
        (await QueryAsync(ctx => ctx.Users.AnyAsync(u => u.Email == "anna@example.com"))).Should().BeFalse();
    }

    [Fact]
    public async Task WithoutConfirmation_IsRefused()
    {
        var act = () => SendAsync(new ImportMembers(TestDataSeed.ClubId, Request(rows: Row(2, "Anna", "Berger", "anna@example.com")) with { ConfirmedProcessingAllowed = false }));

        (await act.Should().ThrowAsync<PreconditionException>()).Which.ErrorCode.Should().Be(nameof(MemberImportErrorCode.MemberImportProcessingNotConfirmed));
    }

    [Fact]
    public async Task SkippedRows_AreCounted_AndNotImported()
    {
        var result = await SendAsync(new ImportMembers(TestDataSeed.ClubId, Request(rows:
        [
            Row(2, "Anna", "Berger", "family@example.com"),
            Row(3, "Bernd", "Berger", "family@example.com"),
            Row(4, "Carl", "Clark", null),
        ])));

        result.Should().Be(new ImportMembersResult(1, 0, false, 2));
        (await QueryAsync(ctx => ctx.Users.CountAsync(u => u.FirstName == "Bernd" || u.FirstName == "Carl"))).Should().Be(0);
    }

    [Fact]
    public async Task SecondImportOfTheSameFile_AddsNobody()
    {
        MemberImportRowModel[] rows = [Row(2, "Anna", "Berger", "family@example.com"), Row(3, "Lena", "Berger", "family@example.com", "2015-03-02")];
        await SendAsync(new ImportMembers(TestDataSeed.ClubId, Request(rows: rows)));

        var preview = await SendAsync(new PreviewMemberImport(TestDataSeed.ClubId, Request(rows: rows)));

        preview.Rows.Select(r => r.Status).Should().Equal(SharedStatus.AlreadyMember, SharedStatus.AlreadyMember);
        var act = () => SendAsync(new ImportMembers(TestDataSeed.ClubId, Request(rows: rows)));
        await act.Should().ThrowAsync<PreconditionException>();
    }

    [Fact]
    public async Task TooManyRows_AreRefused()
    {
        var rows = Enumerable.Range(1, MemberImportPlanner.MaxRows + 1).Select(i => Row(i, "A", "B", $"a{i}@example.com")).ToArray();

        var act = () => SendAsync(new PreviewMemberImport(TestDataSeed.ClubId, Request(rows: rows)));

        (await act.Should().ThrowAsync<PreconditionException>()).Which.ErrorCode.Should().Be(nameof(MemberImportErrorCode.MemberImportTooManyRows));
    }

    private Task<int> AddAccount(string email, string firstName, string lastName)
        => QueryAsync(async ctx =>
        {
            var user = new User(email, email, firstName, lastName, new DateOnly(1985, 1, 1), Gender.Female) { NormalizedEmail = email.ToUpperInvariant() };
            ctx.Add(user);
            await ctx.SaveChangesAsync();
            return user.Id;
        });

    private Task<int> AddActiveSeason()
        => QueryAsync(async ctx =>
        {
            var today = DateOnly.FromDateTime(DateTime.UtcNow);
            var season = new Season(TestDataSeed.ClubId, new DateOnlyInterval(today.AddDays(-30), today.AddDays(30)));
            ctx.Add(season);
            await ctx.SaveChangesAsync();
            return season.Id;
        });
}

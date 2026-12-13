using Bookennis.Api.Business.Admin;
using Bookennis.Api.Tests.TestUtils;
using Bookennis.Domain.Exceptions;
using Bookennis.Domain.Members;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Bookennis.Api.Tests.Business.Admin;

public class AdminRemoveClubMemberTests(TestFixture fixture) : PlatformTestBase(fixture)
{
    [Fact]
    public async Task AdminRemoveClubMember_RemovesMember()
    {
        // Create a member to remove
        var (clubId, memberId) = await QueryAsync(async ctx =>
        {
            var club = ctx.TestData().Club;
            var newUser = new Domain.User.User("removeme@test.com", "removeme@test.com", "Remove", "Me", new DateOnly(1990, 1, 1), Bookennis.Domain.User.Gender.Male);
            ctx.Add(newUser);
            await ctx.SaveChangesAsync();
            var member = new ClubMember(newUser.Id, club.Id, [MemberRole.User]);
            ctx.Add(member);
            await ctx.SaveChangesAsync();
            return (club.Id, member.Id);
        });

        ClearTenantId();

        await SendAsync(new AdminRemoveClubMember(clubId, memberId));

        var exists = await QueryAsync(ctx => ctx.ClubMembers.AnyAsync(m => m.Id == memberId));
        exists.Should().BeFalse();
    }

    [Fact]
    public async Task AdminRemoveClubMember_NonExistentMember_ThrowsEntityNotFoundException()
    {
        var clubId = Query(ctx => ctx.TestData().Club.Id);
        ClearTenantId();

        var act = () => SendAsync(new AdminRemoveClubMember(clubId, 999999));

        await act.Should().ThrowAsync<Fusonic.Extensions.Common.Entities.EntityNotFoundException>();
    }

    [Fact]
    public async Task AdminRemoveClubMember_LastAdmin_IsRefused()
    {
        ClearTenantId();

        var act = () => SendAsync(new AdminRemoveClubMember(TestDataSeed.ClubId, TestDataSeed.Member2Id));

        (await act.Should().ThrowAsync<PreconditionException>()).Which.ErrorCode.Should().Be(nameof(AdminRemoveClubMember.ErrorCode.LastClubAdmin));
        (await QueryAsync(ctx => ctx.ClubMembers.AnyAsync(m => m.Id == TestDataSeed.Member2Id))).Should().BeTrue();
    }

    [Fact]
    public async Task AdminRemoveClubMember_RemovesTheFamilyLinks_AndTheEmptyUpcomingBookings()
    {
        // FamilyMember.MemberId has no foreign key: without MemberRemoval the family would point at a member that is gone
        var seeded = await QueryAsync(async ctx =>
        {
            var parent = await MemberSeed.AddUserWithMember(ctx, "parent-removed@test.com");
            var child = await MemberSeed.AddChild(ctx, parent.UserId, "Kid");
            return new
            {
                Parent = parent,
                FamilyId = await MemberSeed.AddFamily(ctx, [parent.MemberId], [child.MemberId]),
                Upcoming = await MemberSeed.AddBooking(ctx, DateTimeOffset.UtcNow.AddDays(2), parent.MemberId),
            };
        });
        ClearTenantId();

        await SendAsync(new AdminRemoveClubMember(TestDataSeed.ClubId, seeded.Parent.MemberId));

        await QueryAsync(async ctx =>
        {
            (await ctx.FamilyMembers.AnyAsync(f => f.MemberId == seeded.Parent.MemberId)).Should().BeFalse();
            (await ctx.Families.AnyAsync(f => f.Id == seeded.FamilyId)).Should().BeFalse("a family without a parent is deleted");
            (await ctx.Bookings.AnyAsync(b => b.Id == seeded.Upcoming)).Should().BeFalse();
        });
    }
}

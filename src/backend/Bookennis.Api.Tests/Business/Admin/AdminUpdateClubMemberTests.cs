using Bookennis.Api.Business.Admin;
using Bookennis.Api.Tests.TestUtils;
using Bookennis.Api.Business.Members;
using Bookennis.Domain.Clubs;
using Bookennis.Domain.Exceptions;
using Bookennis.Domain.Members;
using Bookennis.Global.Intervals;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Bookennis.Api.Tests.Business.Admin;

public class AdminUpdateClubMemberTests(TestFixture fixture) : PlatformTestBase(fixture)
{
    [Fact]
    public async Task AdminUpdateClubMember_UpdatesMemberRolesAndOptions()
    {
        var (clubId, memberId) = Query(ctx =>
        {
            var member = ctx.TestData().Member1;
            return (member.ClubId, member.Id);
        });

        await SendAsync(new AdminUpdateClubMember(clubId, memberId, [MemberRole.Admin], AllowedSeasonIds: [], BookingsPerWeek: 10));

        var member = await QueryAsync(ctx => ctx.ClubMembers.SingleAsync(m => m.Id == memberId));
        member.UserRoles.Should().Contain(MemberRole.Admin);
        member.BookingsPerWeek.Should().Be(10);
    }

    [Fact]
    public async Task AdminUpdateClubMember_TakingAdminFromTheLastAdmin_IsRefused()
    {
        var act = () => SendAsync(new AdminUpdateClubMember(TestDataSeed.ClubId, TestDataSeed.Member2Id, [MemberRole.User], AllowedSeasonIds: [], BookingsPerWeek: 3));

        (await act.Should().ThrowAsync<PreconditionException>()).Which.ErrorCode.Should().Be(nameof(UpdateMemberRoles.ErrorCode.LastAdminCannotBeRemoved));
        (await QueryAsync(ctx => ctx.ClubMembers.SingleAsync(m => m.Id == TestDataSeed.Member2Id))).UserRoles.Should().Contain(MemberRole.Admin);
    }

    [Fact]
    public async Task AdminUpdateClubMember_IgnoresSeasonsOfAnotherClub()
    {
        var foreignSeasonId = await QueryAsync(async ctx =>
        {
            var otherClub = new Club("Other club", new TimeOnlyInterval(new TimeOnly(8, 0), new TimeOnly(20, 0)), new TimeOnlyInterval(new TimeOnly(17, 0), new TimeOnly(20, 0)), [], null);
            ctx.Add(otherClub);
            await ctx.SaveChangesAsync();
            var season = new Season(otherClub.Id, new DateOnlyInterval(new DateOnly(2026, 1, 1), new DateOnly(2026, 12, 31)));
            ctx.Add(season);
            await ctx.SaveChangesAsync();
            return season.Id;
        });

        await SendAsync(new AdminUpdateClubMember(TestDataSeed.ClubId, TestDataSeed.Member1Id, [MemberRole.User], AllowedSeasonIds: [foreignSeasonId], BookingsPerWeek: 3));

        (await QueryAsync(ctx => ctx.MemberSeasons.AnyAsync(s => s.MemberId == TestDataSeed.Member1Id && s.SeasonId == foreignSeasonId))).Should().BeFalse();
    }
}

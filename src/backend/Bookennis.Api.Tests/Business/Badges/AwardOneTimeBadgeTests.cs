using Bookennis.Api.Business.Badges;
using Bookennis.Api.Tests.TestUtils;
using Bookennis.Domain.Clubs;
using Bookennis.Domain.Members;
using Bookennis.Domain.User;
using Bookennis.Global.Intervals;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Bookennis.Api.Tests.Business.Badges;

public class AwardOneTimeBadgeTests(TestFixture fixture) : TestBase(fixture)
{
    [Fact]
    public async Task AwardOneTimeBadge_MultipleMembers_AwardsAll()
    {
        var (clubId, badgeId, member1Id, member2Id) = await SeedBadge();

        await SendAsync(new AwardOneTimeBadge(clubId, badgeId, [member1Id, member2Id]));

        var awardedMemberIds = await QueryAsync(ctx => ctx.MemberOneTimeBadges
            .Where(motb => motb.OneTimeBadgeId == badgeId)
            .Select(motb => motb.MemberId)
            .ToListAsync());

        awardedMemberIds.Should().BeEquivalentTo([member1Id, member2Id]);
    }

    [Fact]
    public async Task AwardOneTimeBadge_MemberAlreadyAwarded_IsIdempotent()
    {
        var (clubId, badgeId, member1Id, member2Id) = await SeedBadge();

        await SendAsync(new AwardOneTimeBadge(clubId, badgeId, [member1Id]));
        await SendAsync(new AwardOneTimeBadge(clubId, badgeId, [member1Id, member2Id]));

        var awardedMemberIds = await QueryAsync(ctx => ctx.MemberOneTimeBadges
            .Where(motb => motb.OneTimeBadgeId == badgeId)
            .Select(motb => motb.MemberId)
            .ToListAsync());

        awardedMemberIds.Should().BeEquivalentTo([member1Id, member2Id]);
    }

    [Fact]
    public async Task AwardOneTimeBadge_MemberOfAnotherClub_IsSkipped()
    {
        var (clubId, badgeId, member1Id, _) = await SeedBadge();
        var otherClubMemberId = await QueryAsync(async ctx =>
        {
            var other = new Club("Other club", new TimeOnlyInterval(new TimeOnly(8, 0), new TimeOnly(22, 0)), new TimeOnlyInterval(new TimeOnly(17, 0), new TimeOnly(20, 0)), []);
            ctx.Clubs.Add(other);
            var user = new User("other-club@test.com", "other-club@test.com", "Other", "Club", new DateOnly(1990, 1, 1), Gender.Female);
            ctx.Add(user);
            await ctx.SaveChangesAsync();
            var member = new ClubMember(user.Id, other.Id, [MemberRole.User]);
            ctx.Add(member);
            await ctx.SaveChangesAsync();
            return member.Id;
        });

        // A badge manager of this club can't give the club's badge to somebody of another club (nor to a member id that doesn't exist)
        await SendAsync(new AwardOneTimeBadge(clubId, badgeId, [member1Id, otherClubMemberId, int.MaxValue]));

        var awardedMemberIds = await QueryAsync(ctx => ctx.MemberOneTimeBadges
            .Where(motb => motb.OneTimeBadgeId == badgeId)
            .Select(motb => motb.MemberId)
            .ToListAsync());

        awardedMemberIds.Should().Equal(member1Id);
    }

    [Fact]
    public async Task AwardOneTimeBadge_SameMemberTwiceInTheList_AwardsOnce()
    {
        var (clubId, badgeId, member1Id, _) = await SeedBadge();

        await SendAsync(new AwardOneTimeBadge(clubId, badgeId, [member1Id, member1Id]));

        (await QueryAsync(ctx => ctx.MemberOneTimeBadges.CountAsync(motb => motb.OneTimeBadgeId == badgeId))).Should().Be(1);
    }

    private async Task<(int ClubId, int BadgeId, int Member1Id, int Member2Id)> SeedBadge()
    {
        return await QueryAsync(async ctx =>
        {
            var testData = ctx.TestData();
            var clubId = testData.Club.Id;
            var season = new Season(clubId, new DateOnlyInterval(new DateOnly(2025, 1, 1), new DateOnly(2025, 12, 31)));
            ctx.Add(season);
            await ctx.SaveChangesAsync();

            var badge = new OneTimeBadge(clubId, season.Id, "Singles Champion Men", "Description");
            ctx.Add(badge);
            await ctx.SaveChangesAsync();

            return (clubId, badge.Id, testData.Member1.Id, testData.Member2.Id);
        });
    }
}

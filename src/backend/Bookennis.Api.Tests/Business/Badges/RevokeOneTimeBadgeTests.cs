using Bookennis.Api.Business.Badges;
using Bookennis.Api.Tests.TestUtils;
using Bookennis.Domain.Clubs;
using Bookennis.Domain.Members;
using Bookennis.Global.Intervals;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Bookennis.Api.Tests.Business.Badges;

public class RevokeOneTimeBadgeTests(TestFixture fixture) : TestBase(fixture)
{
    [Fact]
    public async Task RevokeOneTimeBadge_AwardedMember_RemovesAward()
    {
        var (clubId, badgeId, memberId) = await SeedAwardedBadge();

        await SendAsync(new RevokeOneTimeBadge(clubId, badgeId, memberId));

        var exists = await QueryAsync(ctx => ctx.MemberOneTimeBadges.AnyAsync(motb => motb.OneTimeBadgeId == badgeId && motb.MemberId == memberId));
        exists.Should().BeFalse();
    }

    [Fact]
    public async Task RevokeOneTimeBadge_NotAwarded_DoesNotThrow()
    {
        var (clubId, badgeId, memberId) = await SeedAwardedBadge();

        await SendAsync(new RevokeOneTimeBadge(clubId, badgeId, memberId));
        var act = () => SendAsync(new RevokeOneTimeBadge(clubId, badgeId, memberId));

        await act.Should().NotThrowAsync();
    }

    [Fact]
    public async Task RevokeOneTimeBadge_BadgeOfAnotherClub_KeepsTheAward()
    {
        var (_, badgeId, memberId) = await SeedAwardedBadge();
        var otherClubId = await QueryAsync(async ctx =>
        {
            var other = new Club("Other club", new TimeOnlyInterval(new TimeOnly(8, 0), new TimeOnly(22, 0)), new TimeOnlyInterval(new TimeOnly(17, 0), new TimeOnly(20, 0)), []);
            ctx.Clubs.Add(other);
            await ctx.SaveChangesAsync();
            return other.Id;
        });

        // The badge manager of another club sends the ids of this club's badge and member
        var act = () => SendAsync(new RevokeOneTimeBadge(otherClubId, badgeId, memberId));

        await act.Should().ThrowAsync<Fusonic.Extensions.Common.Entities.EntityNotFoundException>();
        (await QueryAsync(ctx => ctx.MemberOneTimeBadges.AnyAsync(motb => motb.OneTimeBadgeId == badgeId && motb.MemberId == memberId))).Should().BeTrue();
    }

    private async Task<(int ClubId, int BadgeId, int MemberId)> SeedAwardedBadge()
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

            ctx.Add(new MemberOneTimeBadge(testData.Member1.Id, badge.Id));
            await ctx.SaveChangesAsync();

            return (clubId, badge.Id, testData.Member1.Id);
        });
    }
}

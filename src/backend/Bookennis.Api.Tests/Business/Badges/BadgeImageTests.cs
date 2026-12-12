using Bookennis.Api.Business.Badges;
using Bookennis.Domain.Clubs;
using Bookennis.Global.Intervals;
using FluentAssertions;
using Xunit;

namespace Bookennis.Api.Tests.Business.Badges;

/// <summary>The (also anonymous) badge image endpoints only serve the badges of the club in the route.</summary>
public class BadgeImageTests(TestFixture fixture) : TestBase(fixture)
{
    [Fact]
    public async Task GetBadgeTierImage_OwnClub_ReturnsImage_OtherClub_ReturnsNothing()
    {
        var (tierId, _, otherClubId) = await Seed();

        (await SendAsync(new GetBadgeTierImage(TestDataSeed.ClubId, tierId))).Should().NotBeNull();
        (await SendAsync(new GetBadgeTierImage(otherClubId, tierId))).Should().BeNull();
    }

    [Fact]
    public async Task GetOneTimeBadgeImage_OwnClub_ReturnsImage_OtherClub_ReturnsNothing()
    {
        var (_, oneTimeBadgeId, otherClubId) = await Seed();

        (await SendAsync(new GetOneTimeBadgeImage(TestDataSeed.ClubId, oneTimeBadgeId))).Should().NotBeNull();
        (await SendAsync(new GetOneTimeBadgeImage(otherClubId, oneTimeBadgeId))).Should().BeNull();
    }

    private Task<(int TierId, int OneTimeBadgeId, int OtherClubId)> Seed()
        => QueryAsync(async ctx =>
        {
            var other = new Club("Other club", new TimeOnlyInterval(new TimeOnly(8, 0), new TimeOnly(22, 0)), new TimeOnlyInterval(new TimeOnly(17, 0), new TimeOnly(20, 0)), []);
            ctx.Clubs.Add(other);
            var season = new Season(TestDataSeed.ClubId, new DateOnlyInterval(new DateOnly(2025, 1, 1), new DateOnly(2025, 12, 31)));
            ctx.Add(season);
            await ctx.SaveChangesAsync();

            var tier = new BadgeTier(TestDataSeed.ClubId, season.Id, 1, "Bronze", "", 5, 1);
            var oneTimeBadge = new OneTimeBadge(TestDataSeed.ClubId, season.Id, "Champion", "");
            ctx.AddRange(tier, oneTimeBadge);
            await ctx.SaveChangesAsync();

            ctx.Add(new BadgeTierImage(tier.Id, [1, 2, 3], "image/jpeg"));
            ctx.Add(new OneTimeBadgeImage(oneTimeBadge.Id, [1, 2, 3], "image/jpeg"));
            await ctx.SaveChangesAsync();

            return (tier.Id, oneTimeBadge.Id, other.Id);
        });
}

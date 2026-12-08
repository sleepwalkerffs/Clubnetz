using Bookennis.Api.Business.Clubs;
using Bookennis.Api.Tests.Business.CourtBlockings;
using Bookennis.Api.Tests.Business.PlayRequests;
using Bookennis.Api.Tests.TestUtils;
using Bookennis.Domain.Courts;
using Bookennis.Domain.CourtSales;
using Bookennis.Domain.Exceptions;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Bookennis.Api.Tests.Business.Clubs;

public class DeleteCourtTests(TestFixture fixture) : TestBase(fixture)
{
    private Task<int> AddCourt() => QueryAsync(async ctx =>
    {
        var court = new Court(TestDataSeed.ClubId, "Spare court", "S", 100);
        ctx.Courts.Add(court);
        await ctx.SaveChangesAsync();
        return court.Id;
    });

    [Fact]
    public async Task DeleteCourt_UnusedCourt_IsDeletedAndTakenOutOfPlayModesPriceRulesAndBlockings()
    {
        var courtId = await AddCourt();
        var (playModeId, onlyRuleId, sharedRuleId, onlyBlockingId, sharedBlockingId) = await QueryAsync(async ctx =>
        {
            var playMode = await ctx.PlayModes.FirstAsync(p => p.ClubId == TestDataSeed.ClubId);
            playMode.RestrictToCourts([TestDataSeed.Court1Id, courtId]);
            var onlyRule = new CourtPriceRule(TestDataSeed.ClubId, new CourtPriceRule.RuleData([courtId], [DayOfWeek.Monday], new TimeOnly(8, 0), new TimeOnly(10, 0), 1000, "Only"));
            var sharedRule = new CourtPriceRule(TestDataSeed.ClubId, new CourtPriceRule.RuleData([TestDataSeed.Court1Id, courtId], [DayOfWeek.Tuesday], new TimeOnly(8, 0), new TimeOnly(10, 0), 1000, "Shared"));
            ctx.CourtPriceRules.AddRange(onlyRule, sharedRule);
            await ctx.SaveChangesAsync();
            var onlyBlocking = await CourtBlockingSeed.Seed(ctx, CourtBlockingSeed.Data(courtIds: [courtId]));
            var sharedBlocking = await CourtBlockingSeed.Seed(ctx, CourtBlockingSeed.Data(courtIds: [TestDataSeed.Court1Id, courtId]));
            return (playMode.Id, onlyRule.Id, sharedRule.Id, onlyBlocking.Id, sharedBlocking.Id);
        });

        await SendAsync(new DeleteCourt(courtId));

        await QueryAsync(async ctx =>
        {
            (await ctx.Courts.AnyAsync(c => c.Id == courtId)).Should().BeFalse();
            (await ctx.PlayModes.SingleAsync(p => p.Id == playModeId)).CourtIds.Should().Equal(TestDataSeed.Court1Id);
            (await ctx.CourtPriceRules.AnyAsync(r => r.Id == onlyRuleId)).Should().BeFalse("an empty list would price every court");
            (await ctx.CourtPriceRules.SingleAsync(r => r.Id == sharedRuleId)).CourtIds.Should().Equal(TestDataSeed.Court1Id);
            (await ctx.CourtBlockings.AnyAsync(b => b.Id == onlyBlockingId)).Should().BeFalse();
            (await ctx.CourtBlockings.Include(b => b.Courts).SingleAsync(b => b.Id == sharedBlockingId)).Courts.Select(c => c.CourtId)
                .Should().Equal(TestDataSeed.Court1Id);
            return true;
        });
    }

    [Fact]
    public async Task DeleteCourt_CourtWithAPastBooking_IsRefused()
    {
        var courtId = await AddCourt();
        await QueryAsync(ctx => CourtBlockingSeed.SeedBooking(ctx, DateOnly.FromDateTime(DateTime.UtcNow).AddDays(-30), 10, courtId));

        var act = () => SendAsync(new DeleteCourt(courtId));

        (await act.Should().ThrowAsync<PreconditionException>()).Which.ErrorCode.Should().Be(nameof(Court.ErrorCode.CourtHasBookings));
        (await QueryAsync(ctx => ctx.Courts.AnyAsync(c => c.Id == courtId))).Should().BeTrue();
    }

    [Fact]
    public async Task DeleteCourt_CourtOfAPlayRequest_IsRefused()
    {
        var courtId = await AddCourt();
        await QueryAsync(ctx => PlayRequestSeed.AddRequest(ctx, TestDataSeed.Member1Id, [TestDataSeed.Member2Id], courtIds: [courtId]));

        var act = () => SendAsync(new DeleteCourt(courtId));

        (await act.Should().ThrowAsync<PreconditionException>()).Which.ErrorCode.Should().Be(nameof(Court.ErrorCode.CourtHasBookings));
    }
}

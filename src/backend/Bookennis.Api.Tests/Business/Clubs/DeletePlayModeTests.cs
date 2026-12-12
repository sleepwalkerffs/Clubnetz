using Bookennis.Api.Business.Clubs;
using Bookennis.Api.Tests.TestUtils;
using Bookennis.Domain.Members;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Bookennis.Api.Tests.Business.Clubs;

public class DeletePlayModeTests(TestFixture fixture) : TestBase(fixture)
{
    [Fact]
    public async Task DeletePlayMode_RemovesPlayModeFromClub()
    {
        await QueryAsync(async ctx => await ctx.RemoveMigrationSeedData());

        // Add a play mode first so we can delete it without affecting seeded data
        await SendAsync(new AddPlayMode("ToDelete", [MemberRole.User], System.Drawing.Color.Gray.ToArgb(), 2, false, TimeSpan.FromMinutes(45), false, false));

        var playModeId = await QueryAsync(async ctx =>
        {
            var club = await ctx.Clubs.Include(c => c.PlayModes).SingleAsync();
            return club.PlayModes.Single(p => p.Name == "ToDelete").Id;
        });

        await SendAsync(new DeletePlayMode(playModeId));

        var club = await QueryAsync(ctx => ctx.Clubs.Include(c => c.PlayModes).SingleAsync());
        club.PlayModes.Should().NotContain(p => p.Id == playModeId);
    }

    [Fact]
    public async Task DeletePlayMode_NonExistentPlayMode_ThrowsInvalidOperationException()
    {
        await QueryAsync(async ctx => await ctx.RemoveMigrationSeedData());

        var act = () => SendAsync(new DeletePlayMode(999999));

        await act.Should().ThrowAsync<InvalidOperationException>();
    }
    [Fact]
    public async Task DeletePlayMode_WithAPastBooking_IsRejectedAndKeepsTheBooking()
    {
        var (playModeId, bookingId) = await QueryAsync(async ctx =>
        {
            var playMode = ctx.TestData().Club.AddPlayMode(new Domain.Clubs.Club.PlayModeDto([MemberRole.User], System.Drawing.Color.Gray, null, false, "Used", null, false, false));
            await ctx.SaveChangesAsync();
            var from = DateTimeOffset.UtcNow.AddDays(-20);
            var booking = new Domain.Bookings.Booking(TestDataSeed.ClubId, TestDataSeed.Court1Id, playMode.Id, new Global.Intervals.DateTimeOffsetInterval(from, from.AddHours(1)), "UTC", [TestDataSeed.Member1Id]);
            ctx.Add(booking);
            await ctx.SaveChangesAsync();
            return (playMode.Id, booking.Id);
        });

        var act = () => SendAsync(new DeletePlayMode(playModeId));

        (await act.Should().ThrowAsync<Domain.Exceptions.PreconditionException>()).Which.ErrorCode.Should().Be(nameof(DeletePlayMode.ErrorCode.PlayModeHasBookings));
        (await QueryAsync(ctx => ctx.Bookings.AnyAsync(b => b.Id == bookingId))).Should().BeTrue();
    }
}

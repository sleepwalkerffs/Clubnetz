using Bookennis.Api.Business.Clubs;
using Bookennis.Api.Business.Clubs.DomainEventHandlers;
using Bookennis.Api.Business.Events;
using Bookennis.Api.Business.Push;
using Bookennis.Api.Data;
using Bookennis.Domain.Courts;
using Bookennis.Domain.Courts.Events;
using Fusonic.Extensions.Mediator;
using NSubstitute;
using Bookennis.Api.Tests.TestUtils;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Bookennis.Api.Tests.Business.Clubs;

public class UpdateCourtTests(TestFixture fixture) : TestBase(fixture)
{
    [Fact]
    public async Task UpdateCourt_RenamesCourtAndAlias()
    {
        var courtId = Query(ctx => ctx.TestData().Court1.Id);

        await SendAsync(new UpdateCourt(courtId, "Renamed Court", "RC", null, 5));

        var court = await QueryAsync(ctx => ctx.Courts.SingleAsync(c => c.Id == courtId));
        court.Name.Should().Be("Renamed Court");
        court.Alias.Should().Be("RC");
        court.SortOrder.Should().Be(5);
        court.Inactive.Should().BeNull();
    }

    [Fact]
    public async Task UpdateCourt_SetInactive_SetsInactiveInterval()
    {
        var courtId = Query(ctx => ctx.TestData().Court2.Id);
        var from = DateTimeOffset.UtcNow;
        var to = from.AddDays(7);
        var inactive = new Global.Intervals.DateTimeOffsetInterval(from, to);

        await SendAsync(new UpdateCourt(courtId, "Court 2", "C2", inactive, 1));

        var court = await QueryAsync(ctx => ctx.Courts.SingleAsync(c => c.Id == courtId));
        court.Inactive.Should().NotBeNull();
    }
    [Fact]
    public async Task UpdateCourt_ClosedFromAPastDay_KeepsTheBookingsThatStartedAndDeletesTheUpcomingOnes()
    {
        var now = DateTimeOffset.UtcNow;
        var (pastId, upcomingId) = await QueryAsync(async ctx =>
        {
            var past = await MemberSeed.AddBooking(ctx, now.AddDays(-1), TestDataSeed.Member1Id);
            var upcoming = await MemberSeed.AddBooking(ctx, now.AddDays(1), TestDataSeed.Member1Id);
            return (past, upcoming);
        });

        await SendAsync(new UpdateCourt(TestDataSeed.Court1Id, "Court 1", "C1", new Global.Intervals.DateTimeOffsetInterval(now.AddDays(-3), now.AddDays(3)), 0));
        // Domain events are not dispatched in the tests: run the handler of CourtSetInactiveDomainEvent
        await ScopedAsync(() => new DeleteBookingsOnInactiveCourt(GetInstance<AppDbContext>(), Substitute.For<IMediator>(), IdentityTestHelper.CreateUserAccessor(TestDataSeed.AdminId), Substitute.For<IBookingPushNotifier>())
            .Handle(new DomainEvent<CourtSetInactiveDomainEvent>(typeof(Court).GUID, TestDataSeed.Court1Id, new CourtSetInactiveDomainEvent()), CancellationToken.None));

        var left = await QueryAsync(ctx => ctx.Bookings.Where(b => b.Id == pastId || b.Id == upcomingId).Select(b => b.Id).ToListAsync());
        left.Should().Equal(pastId);
    }
}

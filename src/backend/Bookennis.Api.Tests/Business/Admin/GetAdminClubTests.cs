using Bookennis.Api.Business.Admin;
using Bookennis.Api.Tests.TestUtils;
using FluentAssertions;
using Xunit;

namespace Bookennis.Api.Tests.Business.Admin;

public class GetAdminClubTests(TestFixture fixture) : PlatformTestBase(fixture)
{
    [Fact]
    public async Task GetAdminClub_ReturnsClubDetails()
    {
        var clubId = Query(ctx => ctx.TestData().Club.Id);
        ClearTenantId();

        var result = await SendAsync(new GetAdminClub(clubId));

        result.Id.Should().Be(clubId);
        result.Name.Should().Be("TestClub");
        result.PlayModes.Should().NotBeEmpty();
    }

    [Fact]
    public async Task GetAdminClub_ReturnsNumbersAndAdmins()
    {
        var (clubId, adminId) = Query(ctx => (ctx.TestData().Club.Id, ctx.TestData().Admin.Id));
        ClearTenantId();

        var result = await SendAsync(new GetAdminClub(clubId));

        result.MemberCount.Should().Be(2);
        result.GuestCount.Should().Be(0);
        result.CourtCount.Should().Be(2);
        result.BookingsLast30Days.Should().Be(0);
        result.Admins.Should().ContainSingle(a => a.UserId == adminId);
    }

    [Fact]
    public async Task GetAdminClub_NonExistentClub_ThrowsEntityNotFoundException()
    {
        ClearTenantId();

        var act = () => SendAsync(new GetAdminClub(999999));

        await act.Should().ThrowAsync<Fusonic.Extensions.Common.Entities.EntityNotFoundException>();
    }
}

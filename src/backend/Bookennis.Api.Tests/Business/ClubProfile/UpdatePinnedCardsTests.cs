using Bookennis.Api.Business.ClubProfile;
using Bookennis.Api.Tests.Business.Teams;
using Bookennis.Domain.Members;
using FluentAssertions;
using Fusonic.Extensions.Common.Entities;
using Microsoft.EntityFrameworkCore;
using Xunit;
using Dto = Bookennis.Shared.Controller.ClubProfile;

namespace Bookennis.Api.Tests.Business.ClubProfile;

public class UpdatePinnedCardsTests(TestFixture fixture) : TestBase(fixture)
{
    private const int ClubId = TestDataSeed.ClubId;

    [Fact]
    public async Task PinnedCards_KeepTheirOrder_AndBelongToTheMember()
    {
        (await Pinned(TestDataSeed.UserId)).Should().BeEmpty();

        await SendAsync(new UpdatePinnedCards(ClubId, TestDataSeed.UserId, [MyClubCard.Season, MyClubCard.News]));

        (await Pinned(TestDataSeed.UserId)).Should().Equal(Dto.MyClubCard.Season, Dto.MyClubCard.News);
        (await Pinned(TestDataSeed.AdminId)).Should().BeEmpty();
    }

    [Fact]
    public async Task PinnedCards_AreReplaced()
    {
        await SendAsync(new UpdatePinnedCards(ClubId, TestDataSeed.UserId, [MyClubCard.Season, MyClubCard.News]));
        await SendAsync(new UpdatePinnedCards(ClubId, TestDataSeed.UserId, [MyClubCard.News]));
        (await Pinned(TestDataSeed.UserId)).Should().Equal(Dto.MyClubCard.News);

        await SendAsync(new UpdatePinnedCards(ClubId, TestDataSeed.UserId, []));
        (await Pinned(TestDataSeed.UserId)).Should().BeEmpty();
        Query(ctx => ctx.MemberStartPageSettings.Count()).Should().Be(1);
    }

    [Fact]
    public async Task UnknownAndRepeatedCards_AreLeftOut()
    {
        await SendAsync(new UpdatePinnedCards(ClubId, TestDataSeed.UserId, [MyClubCard.News, (MyClubCard)999, MyClubCard.News, MyClubCard.Family]));

        (await Pinned(TestDataSeed.UserId)).Should().Equal(Dto.MyClubCard.News, Dto.MyClubCard.Family);
    }

    [Fact]
    public async Task UserWhoIsNoMember_Throws()
    {
        var act = () => SendAsync(new UpdatePinnedCards(ClubId, 999_999, [MyClubCard.News]));

        await act.Should().ThrowAsync<EntityNotFoundException>();
    }

    [Fact]
    public async Task PinnedCards_AreDeletedWithTheMember()
    {
        var (userId, memberId) = await QueryAsync(ctx => TeamSeed.AddMember(ctx, "gone", [MemberRole.User]));
        await SendAsync(new UpdatePinnedCards(ClubId, userId, [MyClubCard.News]));

        await QueryAsync(ctx => ctx.ClubMembers.Where(m => m.Id == memberId).ExecuteDeleteAsync());

        Query(ctx => ctx.MemberStartPageSettings.Any()).Should().BeFalse();
    }

    [Fact]
    public void TheEnumOfTheAppHasTheSameValues()
        => Enum.GetValues<Dto.MyClubCard>().Select(c => ((int)c, c.ToString())).Should().Equal(Enum.GetValues<MyClubCard>().Select(c => ((int)c, c.ToString())));

    private async Task<List<Dto.MyClubCard>> Pinned(int userId) => (await SendAsync(new GetClubProfile(userId))).PinnedCards;
}

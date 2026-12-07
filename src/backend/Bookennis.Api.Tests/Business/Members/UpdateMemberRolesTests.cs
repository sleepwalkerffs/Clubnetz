using Bookennis.Api.Business.Members;
using Bookennis.Api.Tests.TestUtils;
using Bookennis.Domain.Billing;
using Bookennis.Domain.Exceptions;
using Bookennis.Domain.Members;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Bookennis.Api.Tests.Business.Members;

public class UpdateMemberRolesTests(TestFixture fixture) : TestBase(fixture)
{
    [Fact]
    public async Task UpdateMemberRoles_ValidRoles_UpdatesSuccessfully()
    {
        var memberId = Query(ctx => ctx.TestData().Member1.Id);

        await SendAsync(new UpdateMemberRoles(memberId, [MemberRole.Admin, MemberRole.Trainer]));

        var member = await QueryAsync(ctx => ctx.ClubMembers.SingleAsync(m => m.Id == memberId));
        member.UserRoles.Should().BeEquivalentTo([MemberRole.Admin, MemberRole.Trainer]);
    }

    [Fact]
    public async Task UpdateMemberRoles_SingleRole_UpdatesSuccessfully()
    {
        var memberId = Query(ctx => ctx.TestData().Member1.Id);

        await SendAsync(new UpdateMemberRoles(memberId, [MemberRole.Maintainer]));

        var member = await QueryAsync(ctx => ctx.ClubMembers.SingleAsync(m => m.Id == memberId));
        member.UserRoles.Should().BeEquivalentTo([MemberRole.Maintainer]);
    }

    [Fact]
    public async Task UpdateMemberRoles_RoleOfAModuleTheClubHasNot_IsRefused()
    {
        var memberId = Query(ctx => ctx.TestData().Member1.Id);

        var act = () => SendAsync(new UpdateMemberRoles(memberId, [MemberRole.User, MemberRole.ClubhouseHost]));

        (await act.Should().ThrowAsync<PreconditionException>()).Which.ErrorDetails.Should().Equal(nameof(MemberRole.ClubhouseHost));
        var member = await QueryAsync(ctx => ctx.ClubMembers.SingleAsync(m => m.Id == memberId));
        member.UserRoles.Should().NotContain(MemberRole.ClubhouseHost);
    }

    [Fact]
    public async Task UpdateMemberRoles_RoleOfABookedModule_IsGiven()
    {
        var memberId = Query(ctx => ctx.TestData().Member1.Id);
        await QueryAsync(async ctx =>
        {
            ctx.Add(new ClubModuleGrant(TestDataSeed.ClubId, ClubModule.Clubhouse, ModuleGrantSource.Granted, DateOnly.FromDateTime(DateTime.UtcNow).AddDays(-2), null, null, null));
            await ctx.SaveChangesAsync();
        });

        await SendAsync(new UpdateMemberRoles(memberId, [MemberRole.User, MemberRole.ClubhouseHost]));

        var member = await QueryAsync(ctx => ctx.ClubMembers.SingleAsync(m => m.Id == memberId));
        member.UserRoles.Should().Contain(MemberRole.ClubhouseHost);
    }

    [Fact]
    public async Task UpdateMemberRoles_RoleOfAModuleThatEnded_StaysWithTheMember()
    {
        var memberId = Query(ctx => ctx.TestData().Member1.Id);
        await QueryAsync(async ctx =>
        {
            var member = await ctx.ClubMembers.SingleAsync(m => m.Id == memberId);
            member.UpdateRoles([MemberRole.User, MemberRole.Auditor]);
            await ctx.SaveChangesAsync();
        });

        // Another role changes, the auditor role of the ended module Accounting stays
        await SendAsync(new UpdateMemberRoles(memberId, [MemberRole.User, MemberRole.Auditor, MemberRole.Trainer]));

        var updated = await QueryAsync(ctx => ctx.ClubMembers.SingleAsync(m => m.Id == memberId));
        updated.UserRoles.Should().BeEquivalentTo([MemberRole.User, MemberRole.Auditor, MemberRole.Trainer]);
    }

    [Theory]
    [InlineData(MemberRole.Treasurer, ClubModule.MemberManagement, true)]
    [InlineData(MemberRole.Treasurer, ClubModule.Accounting, true)]
    [InlineData(MemberRole.Treasurer, ClubModule.Statistics, false)]
    [InlineData(MemberRole.Auditor, ClubModule.Accounting, true)]
    [InlineData(MemberRole.Auditor, ClubModule.OnlinePayments, false)]
    [InlineData(MemberRole.Admin, ClubModule.Statistics, true)]
    public void MemberRoleModules_DecideWhichRolesCanBeGiven(MemberRole role, ClubModule module, bool expected)
        => MemberRoleModules.CanBeGiven(role, [module]).Should().Be(expected);

    [Fact]
    public async Task UpdateMemberRoles_NonExistentMember_ThrowsException()
    {
        var act = () => SendAsync(new UpdateMemberRoles(999999, [MemberRole.User]));

        await act.Should().ThrowAsync<Exception>();
    }
}

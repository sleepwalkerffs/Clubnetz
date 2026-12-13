using System.Transactions;
using Bookennis.Api.Business.Account;
using Bookennis.Api.Tests.TestUtils;
using FluentAssertions;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Bookennis.Api.Tests.Business.Account;

public class FailedPasswordAttemptsTests(TestFixture fixture) : TestBase(fixture)
{
    private static readonly LockoutOptions Lockout = new() { MaxFailedAccessAttempts = 5, DefaultLockoutTimeSpan = TimeSpan.FromMinutes(15) };

    [Fact]
    public async Task TheFifthWrongPassword_LocksTheAccountFor15Minutes_AndTheCountStartsAgain()
    {
        var userId = await NewUser(lockoutEnabled: true);

        for (var i = 0; i < 4; i++)
            await Record(userId);
        (await State(userId)).Should().Be((4, null));

        await Record(userId);

        var (count, lockoutEnd) = await State(userId);
        count.Should().Be(0);
        lockoutEnd.Should().BeCloseTo(DateTimeOffset.UtcNow.AddMinutes(15), TimeSpan.FromMinutes(1));
    }

    [Fact]
    public async Task TheCount_StaysWhenTheTransactionOfTheCommandIsRolledBack()
    {
        // A wrong password ends the command with an exception, which rolls its transaction back
        var userId = await NewUser(lockoutEnabled: true);

        using (new TransactionScope(TransactionScopeAsyncFlowOption.Enabled))
            await Record(userId);

        (await State(userId)).Count.Should().Be(1);
    }

    [Fact]
    public async Task AccountWithoutLockout_IsNotCounted()
    {
        var userId = await NewUser(lockoutEnabled: false);

        await Record(userId);

        (await State(userId)).Should().Be((0, null));
    }

    private Task Record(int userId) => ScopedAsync(() => GetInstance<IFailedPasswordAttempts>().RecordAsync(userId, Lockout));

    private Task<(int Count, DateTimeOffset? LockoutEnd)> State(int userId) => QueryAsync(async ctx =>
    {
        var user = await ctx.Users.AsNoTracking().SingleAsync(u => u.Id == userId);
        return (user.AccessFailedCount, user.LockoutEnd);
    });

    private Task<int> NewUser(bool lockoutEnabled) => QueryAsync(async ctx =>
    {
        var seeded = await MemberSeed.AddUserWithMember(ctx, $"lockout-{Guid.NewGuid():N}@test.com");
        await ctx.Users.Where(u => u.Id == seeded.UserId).ExecuteUpdateAsync(s => s.SetProperty(u => u.LockoutEnabled, lockoutEnabled));
        return seeded.UserId;
    });
}

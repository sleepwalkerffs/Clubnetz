using Bookennis.Api.Business.Admin;
using Bookennis.Api.Tests.TestUtils;
using Bookennis.Domain.User;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Bookennis.Api.Tests.Business.Admin;

public class SyncPlatformAdministratorsTests : TestBase
{
    // Only accounts with a confirmed email count: the seed's accounts are confirmed here
    public SyncPlatformAdministratorsTests(TestFixture fixture) : base(fixture)
        => QueryAsync(ctx => ctx.Users.Where(u => u.Email == Administrator || u.Email == Other)
            .ExecuteUpdateAsync(u => u.SetProperty(x => x.EmailConfirmed, true))).GetAwaiter().GetResult();

    // The seed: user@bookennis.com is a platform administrator, admin@bookennis.com is not
    private const string Administrator = "user@bookennis.com";
    private const string Other = "admin@bookennis.com";

    private Task<List<string>> Administrators() => QueryAsync(ctx =>
        (from role in ctx.UserRoles
         join user in ctx.Users on role.UserId equals user.Id
         where role.RoleId == (int)UserRoles.Administrator
         select user.Email!).ToListAsync());

    [Fact]
    public async Task ListedAccounts_BecomeAdministrators_TheOthersLoseTheRole()
    {
        var stampBefore = await QueryAsync(ctx => ctx.Users.Where(u => u.Email == Administrator).Select(u => u.SecurityStamp).SingleAsync());

        var result = await SendAsync(new SyncPlatformAdministrators($" {Other.ToUpperInvariant()} ; "));

        (await Administrators()).Should().Equal(Other);
        result.Added.Should().HaveCount(1);
        result.Removed.Should().HaveCount(1);
        // The removed administrator's sessions end
        (await QueryAsync(ctx => ctx.Users.Where(u => u.Email == Administrator).Select(u => u.SecurityStamp).SingleAsync())).Should().NotBe(stampBefore);
    }

    [Fact]
    public async Task SeveralAccounts_AreAllAdministrators_AndARepeatChangesNothing()
    {
        await SendAsync(new SyncPlatformAdministrators($"{Administrator},{Other}"));
        var again = await SendAsync(new SyncPlatformAdministrators($"{Other};{Administrator}"));

        (await Administrators()).Should().BeEquivalentTo([Administrator, Other]);
        again.Added.Should().BeEmpty();
        again.Removed.Should().BeEmpty();
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData(" ; ")]
    public async Task WithoutTheSetting_TheAdministratorsStay(string? emails)
    {
        await SendAsync(new SyncPlatformAdministrators(emails));

        (await Administrators()).Should().Equal(Administrator);
    }

    [Fact]
    public async Task AnAccountWithAnUnconfirmedEmail_IsNotMadeAdministrator()
    {
        await QueryAsync(ctx => ctx.Users.Where(u => u.Email == Other).ExecuteUpdateAsync(u => u.SetProperty(x => x.EmailConfirmed, false)));

        var result = await SendAsync(new SyncPlatformAdministrators($"{Administrator};{Other}"));

        (await Administrators()).Should().Equal(Administrator);
        result.WithoutAccount.Should().Equal(Other.ToUpperInvariant());
    }

    [Fact]
    public async Task OnlyEmailsWithoutConfirmedAccount_ChangeNothing()
    {
        var result = await SendAsync(new SyncPlatformAdministrators("typo@example.test"));

        (await Administrators()).Should().Equal(Administrator);
        result.Removed.Should().BeEmpty();
    }

    [Fact]
    public async Task AnEmailWithoutAccount_IsSkipped()
    {
        var result = await SendAsync(new SyncPlatformAdministrators($"{Administrator};mario@example.test"));

        (await Administrators()).Should().Equal(Administrator);
        result.WithoutAccount.Should().Equal("MARIO@EXAMPLE.TEST");
    }
}

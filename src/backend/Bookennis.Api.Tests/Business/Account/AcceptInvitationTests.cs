using Bookennis.Api.Business.Account;
using Bookennis.Api.Infrastructure.Audit;
using Bookennis.Api.Infrastructure.Identity;
using Bookennis.Api.Tests.TestUtils;
using Bookennis.Domain.Exceptions;
using Bookennis.Domain.User;
using FluentAssertions;
using Microsoft.AspNetCore.Identity;
using NSubstitute;
using Xunit;

namespace Bookennis.Api.Tests.Business.Account;

public class AcceptInvitationTests
{
    private readonly User user = new("new@example.com", "new@example.com", "Anna", "Berger", new DateOnly(1980, 1, 1), Gender.Female) { Id = 42 };
    private readonly UserManager<User> userManager = IdentityTestHelper.CreateUserManager();

    public AcceptInvitationTests()
    {
        userManager.FindByEmailAsync("new@example.com").Returns(user);
        userManager.VerifyUserTokenAsync(user, InvitationTokenProvider.ProviderName, InvitationTokenProvider.Purpose, "token").Returns(true);
        userManager.AddPasswordAsync(user, "New-Pass1").Returns(IdentityResult.Success);
    }

    private Task Accept(string email = "new@example.com", string token = "token", bool acceptPrivacyPolicy = true)
        => new AcceptInvitation.Handler(userManager, Substitute.For<IAuditContext>()).Handle(new AcceptInvitation(email, token, "New-Pass1", acceptPrivacyPolicy), CancellationToken.None);

    [Fact]
    public async Task ValidToken_SetsThePassword_ConfirmsTheEmail_AndRecordsThePrivacyPolicy()
    {
        await Accept();

        await userManager.Received(1).AddPasswordAsync(user, "New-Pass1");
        user.EmailConfirmed.Should().BeTrue();
        user.PrivacyPolicyAcceptedAt.Should().NotBeNull();
        await userManager.Received(1).UpdateAsync(user);
        await userManager.Received(1).SetLockoutEndDateAsync(user, null);
    }

    [Fact]
    public async Task PrivacyPolicyNotAccepted_IsRefused()
    {
        var act = () => Accept(acceptPrivacyPolicy: false);

        (await act.Should().ThrowAsync<PreconditionException>()).Which.ErrorCode.Should().Be(nameof(RegisterUser.ErrorCode.PrivacyPolicyNotAccepted));
        await userManager.DidNotReceiveWithAnyArgs().AddPasswordAsync(default!, default!);
    }

    [Fact]
    public async Task WrongToken_UnknownEmail_OrAPasswordAlready_LookTheSame()
    {
        (await FluentActions.Awaiting(() => Accept(token: "bad")).Should().ThrowAsync<PreconditionException>()).Which.ErrorDetails.Should().Equal("InvalidToken");
        (await FluentActions.Awaiting(() => Accept(email: "nobody@example.com")).Should().ThrowAsync<PreconditionException>()).Which.ErrorDetails.Should().Equal("InvalidToken");

        user.PasswordHash = "hash";
        (await FluentActions.Awaiting(() => Accept()).Should().ThrowAsync<PreconditionException>()).Which.ErrorDetails.Should().Equal("InvalidToken");

        await userManager.DidNotReceiveWithAnyArgs().AddPasswordAsync(default!, default!);
    }

    [Fact]
    public async Task WeakPassword_ReportsTheIdentityErrors()
    {
        userManager.AddPasswordAsync(user, "New-Pass1").Returns(IdentityResult.Failed(new IdentityError { Code = "PasswordRequiresDigit" }));

        (await FluentActions.Awaiting(() => Accept()).Should().ThrowAsync<PreconditionException>()).Which.ErrorDetails.Should().Equal("PasswordRequiresDigit");
        user.EmailConfirmed.Should().BeFalse();
    }
}

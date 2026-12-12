using Bookennis.Api.Business.Account;
using Bookennis.Api.Config;
using Bookennis.Api.Infrastructure.Audit;
using Bookennis.Api.Tests.TestUtils;
using Bookennis.Domain.User;
using Fusonic.Extensions.Email;
using Fusonic.Extensions.Mediator;
using NSubstitute;
using Xunit;

namespace Bookennis.Api.Tests.Business.Account;

public class ForgotPasswordTests
{
    private readonly User user = new("admin@example.com", "admin@example.com", "ad", "min", new DateOnly(2000, 1, 1), Gender.Male) { Id = 42 };
    private readonly Microsoft.AspNetCore.Identity.UserManager<User> userManager = IdentityTestHelper.CreateUserManager();
    private readonly IMediator mediator = Substitute.For<IMediator>();

    [Fact]
    public async Task SendsTheLinkToTheStoredAddress_NotToTheTypedOne()
    {
        // Identity finds users by the upper-cased email: "admın@example.com" (dotless i) is upper-cased to ADMIN@EXAMPLE.COM and finds the
        // admin. The link must go to the admin's own address, never to the look-alike address an attacker typed (and owns).
        const string lookAlike = "admın@example.com";
        userManager.FindByEmailAsync(lookAlike).Returns(user);
        userManager.GeneratePasswordResetTokenAsync(user).Returns("the-token");

        await CreateHandler().Handle(new ForgotPassword(lookAlike), CancellationToken.None);

        await mediator.Received(1).Send(Arg.Is<SendEmail>(e => e.Recipient == "admin@example.com"), Arg.Any<CancellationToken>());
        await mediator.DidNotReceive().Send(Arg.Is<SendEmail>(e => e.Recipient == lookAlike), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task UnknownEmail_SendsNothing_AndSucceeds()
    {
        await CreateHandler().Handle(new ForgotPassword("nobody@example.com"), CancellationToken.None);

        await mediator.DidNotReceiveWithAnyArgs().Send(Arg.Any<SendEmail>(), Arg.Any<CancellationToken>());
    }

    private ForgotPassword.Handler CreateHandler()
        => new(userManager, mediator, new AppSettings { AppUrl = "https://clubnetz.test" }, Substitute.For<IAuditContext>());
}

using Bookennis.Api.Business.Admin;
using Bookennis.Api.Business.Billing;
using Bookennis.Api.Business.Billing.Stripe;
using Bookennis.Api.Business.Clubs;
using Bookennis.Domain.Billing;
using Bookennis.Domain.Clubs;
using Bookennis.Domain.Exceptions;
using Bookennis.Global.Intervals;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using NSubstitute;
using NSubstitute.ClearExtensions;
using Xunit;
using Dto = Bookennis.Shared.Controller.Billing;

namespace Bookennis.Api.Tests.Business.Billing;

/// <summary>Free grants without duplicates, the basis, the trial of new clubs, reminders and the pause of the modules of unpaid invoices.</summary>
public class ClubBillingLifecycleTests : TestBase
{
    private const int ClubId = TestDataSeed.ClubId;

    public ClubBillingLifecycleTests(TestFixture fixture) : base(fixture)
    {
        Gateway = GetInstance<IStripeBillingGateway>();
        Gateway.ClearSubstitute(ClearOptions.All);
        Notifier = GetInstance<IBillingNotifier>();
        Notifier.ClearSubstitute(ClearOptions.All);
    }

    private IStripeBillingGateway Gateway { get; }
    private IBillingNotifier Notifier { get; }

    private static DateOnly Today => ClubTimeZone.Today(ClubTimeZone.Default);

    private static Dto.BillingContactDto Contact => new()
    {
        Name = "TC Test", Email = "billing@example.test", Street = "Teststraße 1", ZipCode = "6800", City = "Feldkirch", CountryCode = "at",
    };

    private Task<Dto.ClubBillingDto> Start(params Dto.ClubModule[] modules)
        => SendAsync(new StartClubSubscription(ClubId, new Dto.StartSubscriptionModel { Modules = [.. modules], Contact = Contact }));

    private Task<Dto.ClubBillingDto> Grant(Dto.ClubModule module, DateOnly from, DateOnly? until = null, Dto.ModuleGrantSource source = Dto.ModuleGrantSource.Granted)
        => SendAsync(new GrantClubModules(ClubId, new Dto.GrantModulesModel { Modules = [module], ValidFrom = from, ValidUntil = until, Source = source }, TestDataSeed.AdminId));

    private Task<IReadOnlyList<ClubModule>> ActiveModules() => SendAsync(new GetActiveClubModules(ClubId));

    private Task<ClubBillingInvoice> Invoice(int id) => QueryAsync(ctx => ctx.ClubBillingInvoices.IgnoreQueryFilters().SingleAsync(i => i.Id == id));

    /// <summary>A subscription with Statistics and an open, announced invoice that was due <paramref name="dueDaysAgo"/> days ago.</summary>
    private async Task<int> OverdueInvoice(int dueDaysAgo)
    {
        await Start(Dto.ClubModule.Statistics);
        return await QueryAsync(async ctx =>
        {
            var subscription = await ctx.ClubSubscriptions.IgnoreQueryFilters().SingleAsync(s => s.ClubId == ClubId);
            var invoice = new ClubBillingInvoice(ClubId, subscription.Id, subscription.PriceListId, Today.Year, BillingInvoiceKind.Modules,
                [new BillingInvoiceLine(BillingLineKind.Courts, 1, 5_000, 5_000)], "eur", Today.AddDays(-dueDaysAgo - ClubBillingInvoice.PaymentTermDays), true);
            invoice.AttachStripe("in_overdue", "CN-0009", "https://pay.example.test", null);
            invoice.MarkReadyEmailSent(DateTimeOffset.UtcNow, invoice.IssuedOn);
            ctx.Add(invoice);
            await ctx.SaveChangesAsync();
            return invoice.Id;
        });
    }

    [Fact]
    public async Task GrantClubModules_SecondFreeGrantOfAModule_IsRefusedWithTheEndOfTheFirst()
    {
        await Grant(Dto.ClubModule.Statistics, Today, Today.AddDays(60));

        var act = () => Grant(Dto.ClubModule.Statistics, Today.AddDays(30));

        var error = (await act.Should().ThrowAsync<PreconditionException>()).Which;
        error.ErrorCode.Should().Be(BillingErrorCode.BillingGrantOverlapsFreeGrant.ToString());
        error.ErrorDetails.Should().Equal("Statistics", Today.AddDays(60).ToString("yyyy-MM-dd"));
        (await Grant(Dto.ClubModule.Statistics, Today.AddDays(61))).Grants.Count(g => g.Module == Dto.ClubModule.Statistics).Should().Be(2);
    }

    [Fact]
    public async Task GrantClubModules_DuringAPurchase_IsRefused()
    {
        await Start(Dto.ClubModule.Clubhouse);

        var act = () => Grant(Dto.ClubModule.Clubhouse, Today);

        (await act.Should().ThrowAsync<PreconditionException>()).Which.ErrorCode.Should().Be(BillingErrorCode.BillingGrantOverlapsPurchase.ToString());
        await Grant(Dto.ClubModule.Clubhouse, new DateOnly(Today.Year + 1, 1, 1));
    }

    [Fact]
    public async Task ChangeClubModuleGrantEnd_MovesTheEnd_AndRevokesWithTheDayBeforeTheStart()
    {
        var billing = await Grant(Dto.ClubModule.Accounting, Today.AddDays(-5), Today.AddDays(5));
        var grantId = billing.Grants.Single(g => g.Module == Dto.ClubModule.Accounting).Id;

        var longer = await SendAsync(new ChangeClubModuleGrantEnd(ClubId, grantId, null));
        longer.Grants.Single(g => g.Id == grantId).ValidUntil.Should().BeNull();

        var revoked = await SendAsync(new ChangeClubModuleGrantEnd(ClubId, grantId, Today.AddDays(-6)));
        var grant = revoked.Grants.Single(g => g.Id == grantId);
        grant.IsRevoked.Should().BeTrue();
        grant.RevokedOn.Should().NotBeNull();
        (await ActiveModules()).Should().BeEmpty();
    }

    [Fact]
    public async Task ChangeClubModuleGrantEnd_IntoAnotherFreeGrant_IsRefused()
    {
        var billing = await Grant(Dto.ClubModule.Statistics, Today, Today.AddDays(10));
        await Grant(Dto.ClubModule.Statistics, Today.AddDays(20));
        var first = billing.Grants.Single(g => g.Module == Dto.ClubModule.Statistics).Id;

        var act = () => SendAsync(new ChangeClubModuleGrantEnd(ClubId, first, Today.AddDays(25)));

        (await act.Should().ThrowAsync<PreconditionException>()).Which.ErrorCode.Should().Be(BillingErrorCode.BillingGrantOverlapsFreeGrant.ToString());
    }

    [Fact]
    public async Task ChangeClubModuleGrantEnd_OfAPurchase_IsRefused()
    {
        var billing = await Start(Dto.ClubModule.Statistics);
        var purchase = billing.Grants.First(g => g.Source == Dto.ModuleGrantSource.Purchased);

        var act = () => SendAsync(new ChangeClubModuleGrantEnd(ClubId, purchase.Id, null));

        (await act.Should().ThrowAsync<PreconditionException>()).Which.ErrorCode.Should().Be(BillingErrorCode.BillingGrantNotFree.ToString());
    }

    [Fact]
    public async Task WithoutBasis_NoModuleIsActive_AndTheStatusSaysSo()
    {
        await Grant(Dto.ClubModule.Statistics, Today);
        var basis = (await SendAsync(new GetClubBilling(ClubId))).Grants.Single(g => g.Module == Dto.ClubModule.Basis);

        await SendAsync(new ChangeClubModuleGrantEnd(ClubId, basis.Id, Today.AddDays(-1)));

        (await ActiveModules()).Should().BeEmpty();
        var status = await SendAsync(new GetClubBillingStatus(ClubId));
        status.HasBasis.Should().BeFalse();
        (await SendAsync(new GetClubBilling(ClubId))).HasBasis.Should().BeFalse();
    }

    [Fact]
    public async Task CreateAdminClub_GivesAThirtyDayTrialOfTheBasis()
    {
        var clubId = await SendAsync(new CreateAdminClub("Trial club", new TimeOnlyInterval(new TimeOnly(7, 0), new TimeOnly(22, 0)),
            new TimeOnlyInterval(new TimeOnly(18, 0), new TimeOnly(20, 0)), null));

        var grant = await QueryAsync(ctx => ctx.ClubModuleGrants.IgnoreQueryFilters().SingleAsync(g => g.ClubId == clubId));
        grant.Module.Should().Be(ClubModule.Basis);
        grant.Source.Should().Be(ModuleGrantSource.Trial);
        grant.ValidUntil.Should().Be(grant.ValidFrom.AddDays(CreateAdminClub.TrialDays - 1));
        var status = await SendAsync(new GetClubBillingStatus(clubId));
        status.IsTrial.Should().BeTrue();
        status.BasisUntil.Should().Be(grant.ValidUntil);
    }

    [Fact]
    public async Task SendInvoice_WithATaxRateThatIsNotInclusive_LeavesTheInvoicePending()
    {
        await Start(Dto.ClubModule.Statistics);
        var invoiceId = (await SendAsync(new GetClubBilling(ClubId))).Invoices.Single().Id;
        Gateway.IsConfigured.Returns(true);
        Gateway.CanSendInvoices(Arg.Any<CancellationToken>()).Returns(false);

        await SendAsync(new SendClubBillingInvoice(invoiceId));

        (await Invoice(invoiceId)).Status.Should().Be(BillingInvoiceStatus.Pending);
        await Gateway.DidNotReceive().CreateCustomer(Arg.Any<StripeBillingCustomer>(), Arg.Any<CancellationToken>());
        await Gateway.DidNotReceive().SendInvoice(Arg.Any<string>(), Arg.Any<StripeBillingInvoiceData>(), Arg.Any<string?>(), Arg.Any<Func<string, Task>>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task SendInvoice_AnnouncesTheOpenInvoiceOnce()
    {
        await Start(Dto.ClubModule.Statistics);
        var invoiceId = (await SendAsync(new GetClubBilling(ClubId))).Invoices.Single().Id;
        Gateway.IsConfigured.Returns(true);
        Gateway.CanSendInvoices(Arg.Any<CancellationToken>()).Returns(true);
        Gateway.CreateCustomer(Arg.Any<StripeBillingCustomer>(), Arg.Any<CancellationToken>()).Returns("cus_test");
        Gateway.SendInvoice("cus_test", Arg.Any<StripeBillingInvoiceData>(), Arg.Any<string?>(), Arg.Any<Func<string, Task>>(), Arg.Any<CancellationToken>())
            .Returns(new StripeBillingInvoice("in_sent", "CN-0002", "open", "https://pay.example.test", null));

        await SendAsync(new SendClubBillingInvoice(invoiceId));
        await SendAsync(new ProcessUnpaidClubBillingInvoice(invoiceId));

        await Notifier.Received(1).InvoiceReady(Arg.Is<ClubBillingInvoice>(i => i.Id == invoiceId), Arg.Any<CancellationToken>());
        await Notifier.DidNotReceive().InvoiceReminder(Arg.Any<ClubBillingInvoice>(), Arg.Any<BillingReminderKind>(), Arg.Any<CancellationToken>());
        (await Invoice(invoiceId)).ReadyEmailSentAt.Should().NotBeNull();
    }

    [Fact]
    public async Task UnpaidInvoice_OnItsDueDate_GetsOneReminder()
    {
        var invoiceId = await OverdueInvoice(dueDaysAgo: 0);

        await SendAsync(new ProcessUnpaidClubBillingInvoice(invoiceId));
        await SendAsync(new ProcessUnpaidClubBillingInvoice(invoiceId));

        await Notifier.Received(1).InvoiceReminder(Arg.Is<ClubBillingInvoice>(i => i.Id == invoiceId), BillingReminderKind.DueToday, Arg.Any<CancellationToken>());
        (await ActiveModules()).Should().Equal([ClubModule.Statistics], "nothing is paused on the due date");
    }

    [Fact]
    public async Task OverdueInvoice_PausesTheBookedModules_KeepsTheBasis_AndPaymentBringsThemBack()
    {
        var invoiceId = await OverdueInvoice(dueDaysAgo: ClubBillingInvoice.PauseGraceDays + 1);

        await SendAsync(new ProcessUnpaidClubBillingInvoice(invoiceId));

        (await ActiveModules()).Should().BeEmpty();
        (await SendAsync(new GetClubBillingStatus(ClubId))).HasBasis.Should().BeTrue("the club keeps booking");
        var paused = await Invoice(invoiceId);
        paused.ModulesPausedOn.Should().Be(Today);
        await Notifier.Received(1).ModulesPaused(Arg.Any<ClubBillingInvoice>(), Arg.Is<IReadOnlyList<ClubModule>>(m => m.SequenceEqual(new[] { ClubModule.Statistics })), Arg.Any<CancellationToken>());
        var status = await SendAsync(new GetClubBillingStatus(ClubId));
        status.OpenInvoices.Should().ContainSingle(i => i.Id == invoiceId).Which.ModulesPaused.Should().BeTrue();

        await SendAsync(new ProcessUnpaidClubBillingInvoice(invoiceId));
        await Notifier.Received(1).ModulesPaused(Arg.Any<ClubBillingInvoice>(), Arg.Any<IReadOnlyList<ClubModule>>(), Arg.Any<CancellationToken>());

        await SendAsync(new MarkClubBillingInvoicePaid(ClubId, invoiceId));

        (await ActiveModules()).Should().Equal(ClubModule.Statistics);
    }

    [Fact]
    public async Task OverdueInvoice_PaidAtStripe_BringsTheModulesBackWithTheSync()
    {
        var invoiceId = await OverdueInvoice(dueDaysAgo: 10);
        await SendAsync(new ProcessUnpaidClubBillingInvoice(invoiceId));
        (await ActiveModules()).Should().BeEmpty();

        Gateway.IsConfigured.Returns(true);
        Gateway.GetInvoice("in_overdue", Arg.Any<CancellationToken>()).Returns(new StripeBillingInvoice("in_overdue", "CN-0009", "paid", "https://pay.example.test", null));
        await SendAsync(new SyncClubBillingInvoice("in_overdue"));

        (await Invoice(invoiceId)).Status.Should().Be(BillingInvoiceStatus.Paid);
        (await ActiveModules()).Should().Equal(ClubModule.Statistics);
    }

    [Fact]
    public async Task OverdueInvoice_WithAPaymentOnItsWay_PausesNothing()
    {
        var invoiceId = await OverdueInvoice(dueDaysAgo: 10);
        Gateway.IsConfigured.Returns(true);
        Gateway.GetInvoice("in_overdue", Arg.Any<CancellationToken>()).Returns(new StripeBillingInvoice("in_overdue", "CN-0009", "open", "https://pay.example.test", null, PaymentProcessing: true));
        await SendAsync(new SyncClubBillingInvoice("in_overdue"));

        await SendAsync(new ProcessUnpaidClubBillingInvoice(invoiceId));

        (await Invoice(invoiceId)).ModulesPausedOn.Should().BeNull();
        (await ActiveModules()).Should().Equal(ClubModule.Statistics);
        await Notifier.DidNotReceive().ModulesPaused(Arg.Any<ClubBillingInvoice>(), Arg.Any<IReadOnlyList<ClubModule>>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task VoidedInvoice_PausesNothing_AndSendsNoReminder()
    {
        var invoiceId = await OverdueInvoice(dueDaysAgo: 10);
        await SendAsync(new VoidClubBillingInvoice(ClubId, invoiceId));

        await SendAsync(new ProcessUnpaidClubBillingInvoice(invoiceId));

        (await ActiveModules()).Should().Equal(ClubModule.Statistics);
        await Notifier.DidNotReceive().InvoiceReminder(Arg.Any<ClubBillingInvoice>(), Arg.Any<BillingReminderKind>(), Arg.Any<CancellationToken>());
        await Notifier.DidNotReceive().ModulesPaused(Arg.Any<ClubBillingInvoice>(), Arg.Any<IReadOnlyList<ClubModule>>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task BillingNotifier_EmailsTheBillingContactAndTheClubAdminsOnce_WithThePayButton()
    {
        var invoiceId = await OverdueInvoice(dueDaysAgo: 0);
        var mediator = Substitute.For<Fusonic.Extensions.Mediator.IMediator>();

        await QueryAsync(async ctx =>
        {
            var invoice = await ctx.ClubBillingInvoices.IgnoreQueryFilters().SingleAsync(i => i.Id == invoiceId);
            var notifier = new BillingNotifier(ctx, mediator, new Config.AppSettings { AppUrl = "https://clubnetz.test" });
            await notifier.InvoiceReady(invoice, CancellationToken.None);
        });

        await mediator.Received(1).Send(Arg.Is<Fusonic.Extensions.Email.SendEmail>(e => e.Recipient == "billing@example.test"), Arg.Any<CancellationToken>());
        await mediator.Received(1).Send(Arg.Is<Fusonic.Extensions.Email.SendEmail>(e => e.Recipient == "admin@bookennis.com"
            && ((BillingEmailViewModel)e.ViewModel).ButtonUrl == "https://pay.example.test"
            && ((BillingEmailViewModel)e.ViewModel).AppUrl.EndsWith($"/clubs/{ClubId}/billing")), Arg.Any<CancellationToken>());
        await mediator.DidNotReceive().Send(Arg.Is<Fusonic.Extensions.Email.SendEmail>(e => e.Recipient == "user@bookennis.com"), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task BillingNotifier_DeactivatedClub_SendsNoEmail()
    {
        var invoiceId = await OverdueInvoice(dueDaysAgo: 0);
        var mediator = Substitute.For<Fusonic.Extensions.Mediator.IMediator>();

        await QueryAsync(async ctx =>
        {
            (await ctx.Clubs.IgnoreQueryFilters().SingleAsync(c => c.Id == ClubId)).Deactivate();
            await ctx.SaveChangesAsync();
            var invoice = await ctx.ClubBillingInvoices.IgnoreQueryFilters().SingleAsync(i => i.Id == invoiceId);
            var notifier = new BillingNotifier(ctx, mediator, new Config.AppSettings { AppUrl = "https://clubnetz.test" });
            await notifier.InvoiceReady(invoice, CancellationToken.None);
            await notifier.InvoiceReminder(invoice, BillingReminderKind.DueToday, CancellationToken.None);
            await notifier.ModulesPaused(invoice, [ClubModule.Statistics], CancellationToken.None);
        });

        await mediator.DidNotReceive().Send(Arg.Any<Fusonic.Extensions.Email.SendEmail>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task ChangeClubModuleGrantEnd_RevokingOrShortening_FitsEvenWhenAPurchaseCoversIt()
    {
        await Start(Dto.ClubModule.Statistics);
        var grantId = await QueryAsync(async ctx =>
        {
            // From before grants could not overlap (the migration trims them; a purchase may still cover an older gift)
            var gift = new ClubModuleGrant(ClubId, ClubModule.Statistics, ModuleGrantSource.Founding, Today, null, null, null);
            ctx.Add(gift);
            await ctx.SaveChangesAsync();
            return gift.Id;
        });

        await SendAsync(new ChangeClubModuleGrantEnd(ClubId, grantId, Today.AddDays(10)));
        var revoked = await SendAsync(new ChangeClubModuleGrantEnd(ClubId, grantId, Today.AddDays(-1)));

        revoked.Grants.Single(g => g.Id == grantId).IsRevoked.Should().BeTrue();
    }

    [Fact]
    public async Task ChangeClubModuleGrantEnd_Later_OnlyChecksTheAddedDays()
    {
        var billing = await Grant(Dto.ClubModule.Accounting, Today, Today.AddDays(10));
        await Grant(Dto.ClubModule.Accounting, Today.AddDays(20), Today.AddDays(30));
        var first = billing.Grants.Single(g => g.Module == Dto.ClubModule.Accounting).Id;

        var later = await SendAsync(new ChangeClubModuleGrantEnd(ClubId, first, Today.AddDays(19)));

        later.Grants.Single(g => g.Id == first).ValidUntil.Should().Be(Today.AddDays(19));
    }

    [Fact]
    public async Task PausedModules_MoreModulesOrCourts_AreRefusedUntilTheInvoiceIsPaid()
    {
        var invoiceId = await OverdueInvoice(dueDaysAgo: 10);
        await SendAsync(new ProcessUnpaidClubBillingInvoice(invoiceId));

        var modules = () => SendAsync(new AddClubModules(ClubId, new Dto.AddModulesModel { Modules = [Dto.ClubModule.Accounting] }));
        var courts = () => SendAsync(new AddClubCourts(ClubId, 1));
        var preview = () => SendAsync(new PreviewClubBilling(ClubId, new Dto.BillingPreviewModel { Kind = Dto.BillingInvoiceKind.Courts, Courts = 1 }));

        var error = (await modules.Should().ThrowAsync<PreconditionException>()).Which;
        error.ErrorCode.Should().Be(BillingErrorCode.BillingPausedInvoiceUnpaid.ToString());
        error.ErrorDetails.Should().Equal(Today.Year.ToString(System.Globalization.CultureInfo.InvariantCulture), "CN-0009");
        (await courts.Should().ThrowAsync<PreconditionException>()).Which.ErrorCode.Should().Be(BillingErrorCode.BillingPausedInvoiceUnpaid.ToString());
        (await preview.Should().ThrowAsync<PreconditionException>()).Which.ErrorCode.Should().Be(BillingErrorCode.BillingPausedInvoiceUnpaid.ToString());

        await SendAsync(new MarkClubBillingInvoicePaid(ClubId, invoiceId));
        await SendAsync(new AddClubCourts(ClubId, 1));
    }

    [Fact]
    public async Task VoidingAPausedInvoice_ForgivesIt_AndBringsTheModulesBack()
    {
        var invoiceId = await OverdueInvoice(dueDaysAgo: 10);
        await SendAsync(new ProcessUnpaidClubBillingInvoice(invoiceId));
        (await ActiveModules()).Should().BeEmpty();

        await SendAsync(new VoidClubBillingInvoice(ClubId, invoiceId));

        (await ActiveModules()).Should().Equal([ClubModule.Statistics]);
    }

    [Fact]
    public async Task OverdueInvoice_ModuleThatAFreeGrantKeepsRunning_IsNotReportedAsPaused()
    {
        var invoiceId = await OverdueInvoice(dueDaysAgo: 10);
        await QueryAsync(async ctx =>
        {
            ctx.Add(new ClubModuleGrant(ClubId, ClubModule.Statistics, ModuleGrantSource.Founding, Today.AddDays(-1), null, null, null));
            await ctx.SaveChangesAsync();
        });

        await SendAsync(new ProcessUnpaidClubBillingInvoice(invoiceId));

        (await ActiveModules()).Should().Equal([ClubModule.Statistics]);
        await Notifier.DidNotReceive().ModulesPaused(Arg.Any<ClubBillingInvoice>(), Arg.Any<IReadOnlyList<ClubModule>>(), Arg.Any<CancellationToken>());
        (await Invoice(invoiceId)).ModulesPausedOn.Should().Be(Today, "the purchased grant ended; paying brings it back");
    }

    [Fact]
    public async Task OverdueInvoice_WithNothingToPause_IsNotMarkedPaused_AndGetsItsReminder()
    {
        var invoiceId = await OverdueInvoice(dueDaysAgo: 7);
        await QueryAsync(ctx => ctx.ClubModuleGrants.IgnoreQueryFilters()
            .Where(g => g.ClubId == ClubId && g.Source == ModuleGrantSource.Purchased && g.Module != ClubModule.Basis)
            .ExecuteDeleteAsync());

        await SendAsync(new ProcessUnpaidClubBillingInvoice(invoiceId));

        (await Invoice(invoiceId)).ModulesPausedOn.Should().BeNull();
        await Notifier.Received(1).InvoiceReminder(Arg.Any<ClubBillingInvoice>(), BillingReminderKind.Overdue, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task BillingWork_SyncsGivenUpInvoicesThatPausedModules()
    {
        var invoiceId = await OverdueInvoice(dueDaysAgo: 10);
        await SendAsync(new ProcessUnpaidClubBillingInvoice(invoiceId));
        await QueryAsync(async ctx =>
        {
            var invoice = await ctx.ClubBillingInvoices.IgnoreQueryFilters().SingleAsync(i => i.Id == invoiceId);
            invoice.ApplyStripeStatus(BillingInvoiceStatus.Uncollectible, DateTimeOffset.UtcNow);
            await ctx.SaveChangesAsync();
        });
        Gateway.IsConfigured.Returns(true);

        var work = await SendAsync(new GetClubBillingWork());

        work.OpenStripeInvoiceIds.Should().Contain("in_overdue");
    }

    [Fact]
    public async Task ResendInvoice_WithATaxRateThatIsNotInclusive_IsRefused()
    {
        await Start(Dto.ClubModule.Statistics);
        var invoiceId = (await SendAsync(new GetClubBilling(ClubId))).Invoices.Single().Id;
        Gateway.IsConfigured.Returns(true);
        Gateway.CanSendInvoices(Arg.Any<CancellationToken>()).Returns(false);

        var act = () => SendAsync(new ResendClubBillingInvoice(ClubId, invoiceId));

        (await act.Should().ThrowAsync<PreconditionException>()).Which.ErrorCode.Should().Be(BillingErrorCode.BillingTaxRateNotInclusive.ToString());
    }
}

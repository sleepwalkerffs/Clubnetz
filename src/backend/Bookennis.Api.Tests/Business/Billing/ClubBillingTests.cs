using Bookennis.Api.Business.Billing;
using Bookennis.Api.Business.Billing.Stripe;
using Bookennis.Api.Business.Clubs;
using Bookennis.Api.Business.Payments.Stripe;
using Bookennis.Domain.Billing;
using Bookennis.Domain.Clubs;
using Bookennis.Domain.Exceptions;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using NSubstitute;
using NSubstitute.ClearExtensions;
using Xunit;
using Dto = Bookennis.Shared.Controller.Billing;

namespace Bookennis.Api.Tests.Business.Billing;

public class ClubBillingTests : TestBase
{
    private const int ClubId = TestDataSeed.ClubId;

    public ClubBillingTests(TestFixture fixture) : base(fixture)
    {
        Gateway = GetInstance<IStripeBillingGateway>();
        Gateway.ClearSubstitute(ClearOptions.All);
    }

    private IStripeBillingGateway Gateway { get; }

    private static DateOnly Today => ClubTimeZone.Today(ClubTimeZone.Default);

    private static Dto.BillingContactDto Contact => new()
    {
        Name = "TC Test", Email = "billing@example.test", Street = "Teststraße 1", ZipCode = "6800", City = "Feldkirch", CountryCode = "at",
    };

    private Task<Dto.ClubBillingDto> Start(params Dto.ClubModule[] modules)
        => SendAsync(new StartClubSubscription(ClubId, new Dto.StartSubscriptionModel { Modules = [.. modules], Contact = Contact }));

    private Task<ClubSubscription> Subscription() => QueryAsync(ctx => ctx.ClubSubscriptions.IgnoreQueryFilters().SingleAsync(s => s.ClubId == ClubId));

    private Task<List<ClubBillingInvoice>> Invoices() => QueryAsync(ctx => ctx.ClubBillingInvoices.IgnoreQueryFilters().Where(i => i.ClubId == ClubId).OrderBy(i => i.Id).ToListAsync());

    private Task<int> Courts() => QueryAsync(ctx => ctx.Courts.IgnoreQueryFilters().CountAsync(c => c.ClubId == ClubId));

    [Fact]
    public async Task NewClub_HasNoModules_UntilOneIsGranted()
    {
        (await SendAsync(new GetActiveClubModules(ClubId))).Should().BeEmpty("the seeded club has the basis only");

        await SendAsync(new GrantClubModules(ClubId, new Dto.GrantModulesModel { Modules = [Dto.ClubModule.Statistics], ValidFrom = Today, Note = "Pilot" }, TestDataSeed.AdminId));

        (await SendAsync(new GetActiveClubModules(ClubId))).Should().Equal(ClubModule.Statistics);
        var grant = await QueryAsync(ctx => ctx.ClubModuleGrants.IgnoreQueryFilters().SingleAsync(g => g.ClubId == ClubId && g.Module != ClubModule.Basis));
        grant.Source.Should().Be(ModuleGrantSource.Granted);
        grant.GrantedByUserId.Should().Be(TestDataSeed.AdminId);
    }

    [Fact]
    public async Task EndedGrant_SwitchesTheModuleOff_ButStaysInTheHistory()
    {
        var billing = await SendAsync(new GrantClubModules(ClubId, new Dto.GrantModulesModel { Modules = [Dto.ClubModule.Clubhouse], ValidFrom = Today.AddDays(-10) }, TestDataSeed.AdminId));

        var after = await SendAsync(new EndClubModuleGrant(ClubId, billing.Grants.Single(g => g.Module == Dto.ClubModule.Clubhouse).Id));

        after.ActiveModules.Should().BeEmpty();
        after.Grants.Where(g => g.Module == Dto.ClubModule.Clubhouse).Should().ContainSingle().Which.ValidUntil.Should().Be(Today.AddDays(-1));
        (await SendAsync(new GetClubBilling(ClubId))).Grants.Should().OnlyContain(g => g.Module == Dto.ClubModule.Basis, "the club sees what it has, the platform admin the history");
    }

    [Fact]
    public async Task Start_SwitchesTheModulesOnUntilTheEndOfTheYear_AndInvoicesTheRestOfTheYear()
    {
        var billing = await Start(Dto.ClubModule.Statistics, Dto.ClubModule.SubscriptionPlanner, Dto.ClubModule.Clubhouse);

        billing.ActiveModules.Should().BeEquivalentTo([Dto.ClubModule.Statistics, Dto.ClubModule.SubscriptionPlanner, Dto.ClubModule.Clubhouse]);
        var subscription = await Subscription();
        subscription.StartYear.Should().Be(Today.Year);
        subscription.PaidYear.Should().Be(Today.Year);
        subscription.PaidCourts.Should().Be(await Courts());
        subscription.Contact.CountryCode.Should().Be("AT");

        var grants = await QueryAsync(ctx => ctx.ClubModuleGrants.IgnoreQueryFilters().Where(g => g.ClubId == ClubId && g.Source == ModuleGrantSource.Purchased).ToListAsync());
        grants.Should().HaveCount(4).And.OnlyContain(g => g.ValidFrom == Today && g.ValidUntil == new DateOnly(Today.Year, 12, 31));
        grants.Select(g => g.Module).Should().BeEquivalentTo([ClubModule.Basis, ClubModule.Statistics, ClubModule.SubscriptionPlanner, ClubModule.Clubhouse]);
        var legacyBasis = await QueryAsync(ctx => ctx.ClubModuleGrants.IgnoreQueryFilters().SingleAsync(g => g.ClubId == ClubId && g.Module == ClubModule.Basis && g.Source == ModuleGrantSource.Legacy));
        legacyBasis.ValidUntil.Should().Be(Today.AddDays(-1), "the purchased basis follows it");

        var invoice = (await Invoices()).Should().ContainSingle().Subject;
        invoice.Kind.Should().Be(BillingInvoiceKind.Year);
        invoice.DueOn.Should().Be(Today.AddDays(ClubBillingInvoice.PaymentTermDays));
        invoice.German.Should().BeTrue();
        invoice.Status.Should().Be(BillingInvoiceStatus.Pending, "billing is not configured in the tests, nothing reaches Stripe");
        invoice.Lines.Should().Contain(l => l.Kind == BillingLineKind.License);
        invoice.Lines.Should().Contain(l => l.Kind == BillingLineKind.Courts && l.FromCourt == 1);
        invoice.TotalCents.Should().Be(Math.Max(0, invoice.Lines.Sum(l => l.AmountCents))).And.BePositive();

        // What the preview promised is what was invoiced
        await QueryAsync(async ctx =>
        {
            var priceList = await ctx.BillingPriceLists.SingleAsync(p => p.Id == subscription.PriceListId);
            var expected = BillingInvoiceComposer.Year(subscription, priceList, Today.Year, BillingCalculator.MonthsLeft(Today), subscription.PaidCourts, subscription.PaidMembers, null);
            invoice.TotalCents.Should().Be(Math.Max(0, expected.Sum(l => l.AmountCents)));
        });
    }

    [Fact]
    public async Task Start_EndsTheLegacyGrantsOfThePurchasedModules_AndKeepsTheOthers()
    {
        await QueryAsync(async ctx =>
        {
            ctx.AddRange(
                new ClubModuleGrant(ClubId, ClubModule.Statistics, ModuleGrantSource.Legacy, Today.AddDays(-100), null, null, null),
                new ClubModuleGrant(ClubId, ClubModule.Accounting, ModuleGrantSource.Legacy, Today.AddDays(-100), null, null, null));
            await ctx.SaveChangesAsync();
        });

        await Start(Dto.ClubModule.Statistics);

        var legacy = await QueryAsync(ctx => ctx.ClubModuleGrants.IgnoreQueryFilters().Where(g => g.ClubId == ClubId && g.Source == ModuleGrantSource.Legacy && g.Module != ClubModule.Basis).ToListAsync());
        legacy.Single(g => g.Module == ClubModule.Statistics).ValidUntil.Should().Be(Today.AddDays(-1), "it is paid for from today");
        legacy.Single(g => g.Module == ClubModule.Accounting).ValidUntil.Should().BeNull("the platform admin decides when it ends");
        (await SendAsync(new GetActiveClubModules(ClubId))).Should().BeEquivalentTo([ClubModule.Statistics, ClubModule.Accounting]);
    }

    [Fact]
    public async Task Start_Twice_IsRefused()
    {
        await Start(Dto.ClubModule.Statistics);

        var act = () => Start(Dto.ClubModule.Clubhouse);

        (await act.Should().ThrowAsync<PreconditionException>()).Which.ErrorCode.Should().Be(BillingErrorCode.BillingSubscriptionExists.ToString());
    }

    [Fact]
    public async Task Start_ByTheClub_GetsTheFirstYearDiscountOfThePriceList()
    {
        await Start(Dto.ClubModule.Statistics);

        (await Subscription()).FirstYearDiscountPercent.Should().BeNull("the price list decides");
        var line = (await Invoices()).Single().Lines.Should().ContainSingle(l => l.Kind == BillingLineKind.FirstYearDiscount).Subject;
        line.Percent.Should().Be(20);
    }

    [Fact]
    public async Task AdminStart_WithAFirstYearDiscountForTheClub_UsesIt_AndTheTermsChangeIt()
    {
        await SendAsync(new AdminStartClubSubscription(ClubId, new Dto.AdminStartSubscriptionModel
        {
            Modules = [Dto.ClubModule.Statistics], Contact = Contact, StartYear = Today.Year, FirstYearDiscountPercent = 35,
        }));

        var subscription = await Subscription();
        subscription.FirstYearDiscountPercent.Should().Be(35);
        (await Invoices()).Single().Lines.Should().ContainSingle(l => l.Kind == BillingLineKind.FirstYearDiscount).Which.Percent.Should().Be(35);

        var billing = await SendAsync(new UpdateClubSubscriptionTerms(ClubId, new Dto.UpdateSubscriptionTermsModel
        {
            FirstYearDiscountPercent = 0, GuaranteedUntilYear = subscription.GuaranteedUntilYear, PaidCourts = subscription.PaidCourts, PaidMembers = subscription.PaidMembers,
        }));

        billing.Subscription!.FirstYearDiscountPercent.Should().Be(0);
        (await Subscription()).FirstYearDiscountWith(new BillingPriceList(Today, BillingPriceList.Initial)).Should().Be(0, "0 means no discount");
    }

    [Fact]
    public async Task Renewal_AfterTheFirstYear_ChargesItsMissingMembersWithItsDiscount()
    {
        var lastYear = Today.Year - 1;
        await QueryAsync(async ctx =>
        {
            var priceList = await ctx.BillingPriceLists.OrderBy(p => p.ValidFrom).FirstAsync();
            var subscription = new ClubSubscription(ClubId, priceList, lastYear, [ClubModule.Statistics], BillingContact.Create("TC Test", "billing@example.test", "Weg 1", "6800", "Feldkirch", "AT", null), 0, null);
            subscription.SetPaid(6, 10);
            subscription.MarkBilled(lastYear, 6, 10, new DateOnly(lastYear, 1, 1));
            ctx.Add(subscription);
            ctx.Add(new ClubUsageSnapshot(ClubId, new DateOnly(lastYear, 12, 1), 6, 40));
            await ctx.SaveChangesAsync();
        });

        await SendAsync(new RenewClubSubscription(ClubId));

        var invoice = (await Invoices()).Single();
        invoice.Lines.Should().ContainSingle(l => l.Kind == BillingLineKind.AddedMembers).Which.Percent.Should().Be(20);
        invoice.Lines.Should().NotContain(l => l.Kind == BillingLineKind.FirstYearDiscount, "the new year is not the first");
    }

    [Fact]
    public async Task Preview_MatchesTheInvoiceOfTheStart_AndChangesNothing()
    {
        var preview = await SendAsync(new PreviewClubBilling(ClubId, new Dto.BillingPreviewModel { Kind = Dto.BillingInvoiceKind.Year, Modules = [Dto.ClubModule.Accounting] }));

        (await QueryAsync(ctx => ctx.ClubSubscriptions.IgnoreQueryFilters().AnyAsync(s => s.ClubId == ClubId))).Should().BeFalse();

        await Start(Dto.ClubModule.Accounting);
        (await Invoices()).Single().TotalCents.Should().Be(preview.TotalCents);
    }

    [Fact]
    public async Task AddModules_ChargesTheRestOfTheYear_AndAModulePaidForAlreadyComesBackForFree()
    {
        await Start(Dto.ClubModule.Statistics);

        await SendAsync(new AddClubModules(ClubId, new Dto.AddModulesModel { Modules = [Dto.ClubModule.Accounting] }));

        var invoices = await Invoices();
        invoices.Should().HaveCount(2);
        invoices[1].Kind.Should().Be(BillingInvoiceKind.Modules);
        invoices[1].Lines.Should().ContainSingle(l => l.Kind == BillingLineKind.AddedModules);
        (await SendAsync(new GetActiveClubModules(ClubId))).Should().BeEquivalentTo([ClubModule.Statistics, ClubModule.Accounting]);

        // Taken off for next year, it stays this year; booked again, it costs nothing more
        var removed = await SendAsync(new RemoveClubModule(ClubId, Dto.ClubModule.Accounting));
        removed.Subscription!.Modules.Should().Equal(Dto.ClubModule.Statistics);
        removed.ActiveModules.Should().Contain(Dto.ClubModule.Accounting);

        await SendAsync(new AddClubModules(ClubId, new Dto.AddModulesModel { Modules = [Dto.ClubModule.Accounting] }));
        (await Invoices()).Should().HaveCount(2);
        (await Subscription()).Modules.Should().BeEquivalentTo([ClubModule.Statistics, ClubModule.Accounting]);
    }

    [Fact]
    public async Task AddModules_ThatAreBookedAlready_IsRefused()
    {
        await Start(Dto.ClubModule.Statistics);

        var act = () => SendAsync(new AddClubModules(ClubId, new Dto.AddModulesModel { Modules = [Dto.ClubModule.Statistics] }));

        (await act.Should().ThrowAsync<PreconditionException>()).Which.ErrorCode.Should().Be(BillingErrorCode.BillingNothingToAdd.ToString());
    }

    [Fact]
    public async Task CourtLimit_AnotherCourtNeedsToBeBookedFirst()
    {
        // Without a subscription there is no limit
        var withoutSubscription = await SendAsync(new AddCourt("Court 3", "3"));
        withoutSubscription.Should().BePositive();

        await Start(Dto.ClubModule.Statistics);
        var paid = (await Subscription()).PaidCourts;
        paid.Should().Be(await Courts());

        var act = () => SendAsync(new AddCourt("Court 4", "4"));
        var error = (await act.Should().ThrowAsync<PreconditionException>()).Which;
        error.ErrorCode.Should().Be(BillingErrorCode.BillingCourtLimitReached.ToString());

        await SendAsync(new AddClubCourts(ClubId, 1));

        (await Subscription()).PaidCourts.Should().Be(paid + 1);
        (await Invoices()).Last().Kind.Should().Be(BillingInvoiceKind.Courts);
        await SendAsync(new AddCourt("Court 4", "4"));
        (await Courts()).Should().Be(paid + 1);
    }

    [Fact]
    public async Task Renewal_BillsTheNewYear_WithTheMembersThatWereNotPaidFor()
    {
        var lastYear = Today.Year - 1;
        await QueryAsync(async ctx =>
        {
            var priceList = await ctx.BillingPriceLists.OrderBy(p => p.ValidFrom).FirstAsync();
            var subscription = new ClubSubscription(ClubId, priceList, lastYear, [ClubModule.Statistics], BillingContact.Create("TC Test", "billing@example.test", "Weg 1", "6800", "Feldkirch", "AT", null), 0, 0);
            subscription.SetPaid(6, 10);
            subscription.MarkBilled(lastYear, 6, 10);
            ctx.Add(subscription);
            ctx.AddRange(new ClubUsageSnapshot(ClubId, new DateOnly(lastYear, 3, 1), 2, 25), new ClubUsageSnapshot(ClubId, new DateOnly(lastYear, 6, 1), 2, 40));
            await ctx.SaveChangesAsync();
        });

        await SendAsync(new RenewClubSubscription(ClubId));

        var subscription = await Subscription();
        subscription.PaidYear.Should().Be(Today.Year);
        subscription.PaidMembers.Should().Be(40, "the most members of the year before");
        var invoice = (await Invoices()).Should().ContainSingle().Subject;
        invoice.Year.Should().Be(Today.Year);
        invoice.Lines.Should().ContainSingle(l => l.Kind == BillingLineKind.AddedMembers).Which.Quantity.Should().Be(30);
        (await SendAsync(new GetActiveClubModules(ClubId))).Should().Equal(ClubModule.Statistics);

        // Running again changes nothing
        await SendAsync(new RenewClubSubscription(ClubId));
        (await Invoices()).Should().HaveCount(1);
    }

    [Fact]
    public async Task Renewal_OfACancelledSubscription_DoesNothing()
    {
        var lastYear = Today.Year - 1;
        await QueryAsync(async ctx =>
        {
            var priceList = await ctx.BillingPriceLists.OrderBy(p => p.ValidFrom).FirstAsync();
            var subscription = new ClubSubscription(ClubId, priceList, lastYear, [ClubModule.Statistics], BillingContact.Create("TC Test", "billing@example.test", "Weg 1", "6800", "Feldkirch", "AT", null), 0, 0);
            subscription.MarkBilled(lastYear, 2, 10);
            subscription.Cancel(DateTimeOffset.UtcNow);
            ctx.Add(subscription);
            await ctx.SaveChangesAsync();
        });

        await SendAsync(new RenewClubSubscription(ClubId));

        (await Invoices()).Should().BeEmpty();
        (await Subscription()).PaidYear.Should().Be(lastYear);
    }

    [Fact]
    public async Task Renewal_AfterAStartLateInTheYear_ChargesTheMissingMembersOnlyForTheMonthsBilled()
    {
        var lastYear = Today.Year - 1;
        BillingPriceList priceList = null!;
        await QueryAsync(async ctx =>
        {
            priceList = await ctx.BillingPriceLists.OrderBy(p => p.ValidFrom).FirstAsync();
            var subscription = new ClubSubscription(ClubId, priceList, lastYear, [ClubModule.Statistics], BillingContact.Create("TC Test", "billing@example.test", "Weg 1", "6800", "Feldkirch", "AT", null), 0, 0);
            subscription.SetPaid(6, 10);
            subscription.MarkBilled(lastYear, 6, 10, new DateOnly(lastYear, 11, 1));
            ctx.Add(subscription);
            // The summer before the start does not count for the top-up, but for the members of the new year
            ctx.AddRange(new ClubUsageSnapshot(ClubId, new DateOnly(lastYear, 6, 1), 6, 90), new ClubUsageSnapshot(ClubId, new DateOnly(lastYear, 12, 1), 6, 40));
            await ctx.SaveChangesAsync();
        });

        await SendAsync(new RenewClubSubscription(ClubId));

        var subscription = await Subscription();
        subscription.PaidMembers.Should().Be(90, "the new year is billed with the most members of the whole year before");
        subscription.BilledFrom.Should().Be(new DateOnly(Today.Year, 1, 1));
        var line = (await Invoices()).Single().Lines.Should().ContainSingle(l => l.Kind == BillingLineKind.AddedMembers).Subject;
        line.Quantity.Should().Be(30, "40 members in December, 10 paid for");
        line.Months.Should().Be(2);
        line.Percent.Should().BeNull();
        var full = BillingCalculator.YearPrice(priceList, 6, 40, [ClubModule.Statistics]).ListPriceCents - BillingCalculator.YearPrice(priceList, 6, 10, [ClubModule.Statistics]).ListPriceCents;
        line.AmountCents.Should().Be(BillingCalculator.ShareOfYear(full, 2));
    }

    [Fact]
    public async Task Renewal_AfterALapse_BillsTheMonthsLeftFromToday_WithoutATopUp()
    {
        var twoYearsAgo = Today.Year - 2;
        await QueryAsync(async ctx =>
        {
            var priceList = await ctx.BillingPriceLists.OrderBy(p => p.ValidFrom).FirstAsync();
            var subscription = new ClubSubscription(ClubId, priceList, twoYearsAgo, [ClubModule.Statistics], BillingContact.Create("TC Test", "billing@example.test", "Weg 1", "6800", "Feldkirch", "AT", null), 0, 0);
            subscription.SetPaid(6, 10);
            subscription.MarkBilled(twoYearsAgo, 6, 10);
            ctx.Add(subscription);
            ctx.Add(new ClubUsageSnapshot(ClubId, new DateOnly(twoYearsAgo, 12, 1), 6, 80));
            await ctx.SaveChangesAsync();
        });

        await SendAsync(new RenewClubSubscription(ClubId));

        var subscription = await Subscription();
        subscription.PaidYear.Should().Be(Today.Year);
        subscription.BilledFrom.Should().Be(Today);
        var invoice = (await Invoices()).Single();
        invoice.Lines.Should().NotContain(l => l.Kind == BillingLineKind.AddedMembers, "the years in between were not paid and not used");
        if (Today.Month > 1)
            invoice.Lines.Should().ContainSingle(l => l.Kind == BillingLineKind.PartOfYear).Which.Months.Should().Be(BillingCalculator.MonthsLeft(Today));
        var grant = await QueryAsync(ctx => ctx.ClubModuleGrants.IgnoreQueryFilters().SingleAsync(g => g.ClubId == ClubId && g.Source == ModuleGrantSource.Purchased && g.Module != ClubModule.Basis));
        grant.ValidFrom.Should().Be(Today);
    }

    /// <summary>A cancelled subscription whose paid year is over; the club has no other basis (it is locked).</summary>
    private async Task LapsedSubscription(params ClubModule[] modules)
    {
        var lastYear = Today.Year - 1;
        await QueryAsync(async ctx =>
        {
            var priceList = await ctx.BillingPriceLists.OrderBy(p => p.ValidFrom).FirstAsync();
            var subscription = new ClubSubscription(ClubId, priceList, lastYear, modules, BillingContact.Create("TC Test", "billing@example.test", "Weg 1", "6800", "Feldkirch", "AT", null), 0, 0);
            subscription.MarkBilled(lastYear, 2, 10);
            subscription.Cancel(DateTimeOffset.UtcNow);
            ctx.Add(subscription);
            await ctx.ClubModuleGrants.IgnoreQueryFilters().Where(g => g.ClubId == ClubId).ExecuteUpdateAsync(u => u.SetProperty(g => g.ValidUntil, new DateOnly(lastYear, 12, 31)));
            await ctx.SaveChangesAsync();
        });
    }

    [Fact]
    public async Task Resume_AfterALapse_BillsRightAway_AndTheClubIsNoLongerLocked()
    {
        await LapsedSubscription(ClubModule.Statistics);
        (await SendAsync(new GetClubAccess(ClubId))).HasBasis.Should().BeFalse("the paid year is over");

        var billing = await SendAsync(new SetClubSubscriptionCancelled(ClubId, Cancel: false));

        billing.HasBasis.Should().BeTrue("resuming is paying again: the club must not stay locked until the nightly run");
        billing.ActiveModules.Should().Equal(Dto.ClubModule.Statistics);
        var subscription = await Subscription();
        subscription.PaidYear.Should().Be(Today.Year);
        subscription.BilledFrom.Should().Be(Today);
        (await Invoices()).Should().ContainSingle().Which.Kind.Should().Be(BillingInvoiceKind.Year);
    }

    [Fact]
    public async Task RenewalRun_BillsTheNewYearOfActiveSubscriptions_WithoutWaitingForTheNightlyRun()
    {
        await LapsedSubscription(ClubModule.Statistics);
        (await SendAsync(new GetClubSubscriptionsToRenew())).Should().BeEmpty("a cancelled subscription is not renewed");
        await QueryAsync(async ctx =>
        {
            (await ctx.ClubSubscriptions.IgnoreQueryFilters().SingleAsync(s => s.ClubId == ClubId)).Resume();
            await ctx.SaveChangesAsync();
        });
        (await SendAsync(new GetClubSubscriptionsToRenew())).Should().Equal(ClubId);

        await ScopedAsync(() => new ClubBillingJob(GetInstance<Fusonic.Extensions.Mediator.IMediator>(), Microsoft.Extensions.Logging.Abstractions.NullLogger<ClubBillingJob>.Instance).RunRenewals());

        (await Subscription()).PaidYear.Should().Be(Today.Year);
        (await SendAsync(new GetClubAccess(ClubId))).HasBasis.Should().BeTrue();
        (await SendAsync(new GetClubSubscriptionsToRenew())).Should().BeEmpty("the year is billed");
    }

    [Fact]
    public async Task Resume_WhileTheYearIsPaid_BillsNothing()
    {
        await Start(Dto.ClubModule.Statistics);
        await SendAsync(new SetClubSubscriptionCancelled(ClubId, Cancel: true));

        await SendAsync(new SetClubSubscriptionCancelled(ClubId, Cancel: false));

        (await Invoices()).Should().ContainSingle();
        (await Subscription()).IsActive.Should().BeTrue();
    }

    [Fact]
    public async Task AddModules_BeforeTheRenewalOfANewYear_GivesNoGrantForTheYearThatIsOver()
    {
        // Active, but the new year was not billed yet (the renewal runs at night): the renewal bills and grants the module
        await LapsedSubscription(ClubModule.Statistics);
        await QueryAsync(async ctx =>
        {
            (await ctx.ClubSubscriptions.IgnoreQueryFilters().SingleAsync(s => s.ClubId == ClubId)).Resume();
            await ctx.SaveChangesAsync();
        });

        await SendAsync(new AddClubModules(ClubId, new Dto.AddModulesModel { Modules = [Dto.ClubModule.Clubhouse] }));

        (await QueryAsync(ctx => ctx.ClubModuleGrants.IgnoreQueryFilters().AnyAsync(g => g.ClubId == ClubId && g.Source == ModuleGrantSource.Purchased)))
            .Should().BeFalse("a purchase for a year that was never billed must not be recorded");
        (await Subscription()).Modules.Should().Contain(ClubModule.Clubhouse);
    }

    [Fact]
    public async Task VoidInvoice_GivesBackTheCreditItUsed()
    {
        await Start(Dto.ClubModule.Statistics);
        await QueryAsync(async ctx =>
        {
            var subscription = await ctx.ClubSubscriptions.IgnoreQueryFilters().SingleAsync(s => s.ClubId == ClubId);
            subscription.SetTerms(0, 0, 100, subscription.GuaranteedUntilYear);
            await ctx.SaveChangesAsync();
        });

        await SendAsync(new AddClubCourts(ClubId, 4));
        var invoice = (await Invoices()).Last();
        invoice.Lines.Should().ContainSingle(l => l.Kind == BillingLineKind.Credit);
        var used = -invoice.Lines.Single(l => l.Kind == BillingLineKind.Credit).AmountCents;
        (await Subscription()).CreditCents.Should().Be(100 - used);

        await SendAsync(new VoidClubBillingInvoice(ClubId, invoice.Id));

        (await Subscription()).CreditCents.Should().Be(100);
    }

    [Fact]
    public async Task CancelledSubscription_CanStillBookCourtsForTheYearPaidFor()
    {
        await Start(Dto.ClubModule.Statistics);
        await SendAsync(new SetClubSubscriptionCancelled(ClubId, true));
        var paid = (await Subscription()).PaidCourts;

        await SendAsync(new AddClubCourts(ClubId, 1));

        (await Subscription()).PaidCourts.Should().Be(paid + 1);
    }

    [Fact]
    public async Task RecordUsage_WritesOneSnapshotPerDay()
    {
        await SendAsync(new RecordClubUsage(ClubId));
        await SendAsync(new RecordClubUsage(ClubId));

        var snapshot = await QueryAsync(ctx => ctx.ClubUsageSnapshots.IgnoreQueryFilters().SingleAsync(s => s.ClubId == ClubId));
        snapshot.Day.Should().Be(Today);
        snapshot.Courts.Should().Be(await Courts());
    }

    [Fact]
    public async Task PriceList_InUse_CannotBeDeleted_ButANewOneCan()
    {
        await Start(Dto.ClubModule.Statistics);
        var inUse = (await Subscription()).PriceListId;

        var act = () => SendAsync(new DeleteBillingPriceList(inUse));
        (await act.Should().ThrowAsync<PreconditionException>()).Which.ErrorCode.Should().Be(BillingErrorCode.BillingPriceListInUse.ToString());

        var lists = await SendAsync(new GetBillingPriceLists());
        var model = new Dto.SavePriceListModel
        {
            ValidFrom = Today.AddYears(1), LicenseCents = 25_000, PerMemberCents = 50, PriceGuaranteeYears = 3,
            CourtTiers = [new() { FromCourt = 5, PerCourtCents = 3900 }, new() { FromCourt = 1, PerCourtCents = 5900 }],
            ModulePrices = lists.Single(l => l.Id == inUse).ModulePrices, Packages = lists.Single(l => l.Id == inUse).Packages,
        };
        var created = await SendAsync(new CreateBillingPriceList(model));
        created.LicenseCents.Should().Be(25_000);
        created.CourtTiers.Select(t => (t.FromCourt, t.PerCourtCents)).Should().Equal((1, 5900L), (5, 3900L));

        await SendAsync(new DeleteBillingPriceList(created.Id));
        (await SendAsync(new GetBillingPriceLists())).Should().NotContain(l => l.Id == created.Id);
    }

    [Fact]
    public async Task Webhook_TakesOverThePaymentOfTheInvoice()
    {
        await Start(Dto.ClubModule.Statistics);
        var invoiceId = (await Invoices()).Single().Id;
        await QueryAsync(async ctx =>
        {
            var invoice = await ctx.ClubBillingInvoices.IgnoreQueryFilters().SingleAsync(i => i.Id == invoiceId);
            invoice.AttachStripe("in_test", "CN-0001", null, null);
            invoice.ApplyStripeStatus(BillingInvoiceStatus.Open, DateTimeOffset.UtcNow);
            await ctx.SaveChangesAsync();
        });

        Gateway.IsConfigured.Returns(true);
        Gateway.CanSendInvoices(Arg.Any<CancellationToken>()).Returns(true);
        Gateway.ParseWebhookEvent("payload", "signature").Returns(new StripeEventInfo("evt_paid", "invoice.paid", null, "in_test"));
        Gateway.GetInvoice("in_test", Arg.Any<CancellationToken>()).Returns(new StripeBillingInvoice("in_test", "CN-0001", "paid", "https://invoice.example.test", null));

        await SendAsync(new ReceiveBillingWebhook("payload", "signature"));

        var paid = (await Invoices()).Single();
        paid.Status.Should().Be(BillingInvoiceStatus.Paid);
        paid.PaidAt.Should().NotBeNull();
        paid.HostedUrl.Should().Be("https://invoice.example.test");
    }

    [Fact]
    public async Task Webhook_EventOfAConnectedAccount_IsIgnored()
    {
        Gateway.IsConfigured.Returns(true);
        Gateway.CanSendInvoices(Arg.Any<CancellationToken>()).Returns(true);
        Gateway.ParseWebhookEvent("payload", "signature").Returns(new StripeEventInfo("evt_connect", "invoice.paid", "acct_club", "in_club"));

        await SendAsync(new ReceiveBillingWebhook("payload", "signature"));

        (await QueryAsync(ctx => ctx.StripeWebhookEvents.AnyAsync(e => e.EventId == "evt_connect"))).Should().BeFalse();
        await Gateway.DidNotReceive().GetInvoice(Arg.Any<string>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task SendInvoice_CreatesTheCustomerOnce_AndKeepsTheStripeInvoice()
    {
        await Start(Dto.ClubModule.Statistics);
        var invoiceId = (await Invoices()).Single().Id;

        Gateway.IsConfigured.Returns(true);
        Gateway.CanSendInvoices(Arg.Any<CancellationToken>()).Returns(true);
        Gateway.CreateCustomer(Arg.Any<StripeBillingCustomer>(), Arg.Any<CancellationToken>()).Returns("cus_test");
        Gateway.SendInvoice("cus_test", Arg.Any<StripeBillingInvoiceData>(), null, Arg.Any<Func<string, Task>>(), Arg.Any<CancellationToken>())
            .Returns(new StripeBillingInvoice("in_sent", "CN-0002", "open", "https://pay.example.test", "https://pdf.example.test"));

        await SendAsync(new SendClubBillingInvoice(invoiceId));
        await SendAsync(new SendClubBillingInvoice(invoiceId));

        var invoice = (await Invoices()).Single();
        invoice.Status.Should().Be(BillingInvoiceStatus.Open);
        invoice.StripeInvoiceId.Should().Be("in_sent");
        invoice.Number.Should().Be("CN-0002");
        (await Subscription()).StripeCustomerId.Should().Be("cus_test");
        await Gateway.Received(1).CreateCustomer(Arg.Any<StripeBillingCustomer>(), Arg.Any<CancellationToken>());
        await Gateway.Received(1).SendInvoice(Arg.Any<string>(), Arg.Any<StripeBillingInvoiceData>(), Arg.Any<string?>(), Arg.Any<Func<string, Task>>(), Arg.Any<CancellationToken>());
    }
}

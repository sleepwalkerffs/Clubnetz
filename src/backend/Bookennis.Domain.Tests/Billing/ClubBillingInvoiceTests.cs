using Bookennis.Domain.Billing;
using FluentAssertions;
using Xunit;
using static Bookennis.Domain.Tests.Billing.BillingTestData;

namespace Bookennis.Domain.Tests.Billing;

public class ClubBillingInvoiceTests
{
    private static readonly DateOnly IssuedOn = new(2027, 1, 4);
    private static readonly DateTimeOffset Now = new(2027, 1, 10, 9, 0, 0, TimeSpan.Zero);

    private static ClubBillingInvoice Invoice(params long[] amounts)
        => new(ClubId, 1, PriceListId, 2027, BillingInvoiceKind.Year,
            amounts.Select(a => new BillingInvoiceLine(BillingLineKind.Courts, 1, a, a)).ToList(), "eur", IssuedOn, true);

    [Fact]
    public void NewInvoice_IsPendingAndDueInFourteenDays()
    {
        var invoice = Invoice(40_600, -10_000);

        invoice.TotalCents.Should().Be(30_600);
        invoice.Status.Should().Be(BillingInvoiceStatus.Pending);
        invoice.DueOn.Should().Be(new DateOnly(2027, 1, 18));
        invoice.IsSettled.Should().BeFalse();
    }

    [Fact]
    public void NothingToPay_IsPaidRightAway()
    {
        var invoice = Invoice(24_900, -24_900);

        invoice.TotalCents.Should().Be(0);
        invoice.Status.Should().Be(BillingInvoiceStatus.Paid);
        invoice.IsSettled.Should().BeTrue();
    }

    [Fact]
    public void NegativeSum_IsZero()
    {
        var invoice = Invoice(100, -500);

        invoice.TotalCents.Should().Be(0);
        invoice.Status.Should().Be(BillingInvoiceStatus.Paid);
    }

    [Fact]
    public void AttachStripe_OpensAPendingInvoice()
    {
        var invoice = Invoice(30_600);

        invoice.AttachStripe("in_1", "CN-0001", "https://stripe.example.test/i/1", null);
        invoice.AttachStripe("in_1", null, null, "https://stripe.example.test/i/1.pdf");

        invoice.Status.Should().Be(BillingInvoiceStatus.Open);
        invoice.Number.Should().Be("CN-0001");
        invoice.HostedUrl.Should().Be("https://stripe.example.test/i/1");
        invoice.PdfUrl.Should().Be("https://stripe.example.test/i/1.pdf");
    }

    [Fact]
    public void ApplyStripeStatus_Paid_SetsPaidAt()
    {
        var invoice = Invoice(30_600);
        invoice.ApplyStripeStatus(BillingInvoiceStatus.Open, Now);

        invoice.ApplyStripeStatus(BillingInvoiceStatus.Paid, Now);

        invoice.Status.Should().Be(BillingInvoiceStatus.Paid);
        invoice.PaidAt.Should().Be(Now);
        invoice.PaidOutsideStripe.Should().BeFalse();
    }

    [Fact]
    public void ApplyStripeStatus_Pending_IsIgnored()
    {
        var invoice = Invoice(30_600);
        invoice.ApplyStripeStatus(BillingInvoiceStatus.Open, Now);

        invoice.ApplyStripeStatus(BillingInvoiceStatus.Pending, Now);

        invoice.Status.Should().Be(BillingInvoiceStatus.Open);
    }

    [Fact]
    public void ApplyStripeStatus_PaidStaysPaid()
    {
        var invoice = Invoice(30_600);
        invoice.ApplyStripeStatus(BillingInvoiceStatus.Paid, Now);

        invoice.ApplyStripeStatus(BillingInvoiceStatus.Void, Now.AddDays(1));
        invoice.ApplyStripeStatus(BillingInvoiceStatus.Paid, Now.AddDays(2));

        invoice.Status.Should().Be(BillingInvoiceStatus.Paid);
        invoice.PaidAt.Should().Be(Now);
    }

    [Fact]
    public void ApplyStripeStatus_MoneyArrivingAfterUncollectible_IsPaid()
    {
        var invoice = Invoice(30_600);
        invoice.ApplyStripeStatus(BillingInvoiceStatus.Uncollectible, Now);

        invoice.ApplyStripeStatus(BillingInvoiceStatus.Paid, Now.AddDays(5));

        invoice.Status.Should().Be(BillingInvoiceStatus.Paid);
        invoice.PaidAt.Should().Be(Now.AddDays(5));
    }

    [Fact]
    public void Void_AnUnpaidInvoice()
    {
        var invoice = Invoice(30_600);

        invoice.Void();

        invoice.Status.Should().Be(BillingInvoiceStatus.Void);
        invoice.IsSettled.Should().BeTrue();
    }

    [Fact]
    public void Void_PaidOrVoidInvoice_IsRejected()
    {
        var paid = Invoice(30_600);
        paid.ApplyStripeStatus(BillingInvoiceStatus.Paid, Now);
        var voided = Invoice(30_600);
        voided.Void();

        Rejected(paid.Void, BillingErrorCode.BillingInvoiceInvalidStatus);
        Rejected(voided.Void, BillingErrorCode.BillingInvoiceInvalidStatus);
    }

    [Fact]
    public void MarkPaidOutsideStripe_SetsTheFlag()
    {
        var invoice = Invoice(30_600);

        invoice.MarkPaidOutsideStripe(Now);

        invoice.Status.Should().Be(BillingInvoiceStatus.Paid);
        invoice.PaidAt.Should().Be(Now);
        invoice.PaidOutsideStripe.Should().BeTrue();
        Rejected(() => invoice.MarkPaidOutsideStripe(Now), BillingErrorCode.BillingInvoiceInvalidStatus);
    }

    [Fact]
    public void IsOverdue_AfterTheDueDayWhileUnpaid()
    {
        var invoice = Invoice(30_600);

        invoice.IsOverdue(new DateOnly(2027, 1, 18)).Should().BeFalse();
        invoice.IsOverdue(new DateOnly(2027, 1, 19)).Should().BeTrue();

        invoice.ApplyStripeStatus(BillingInvoiceStatus.Open, Now);
        invoice.IsOverdue(new DateOnly(2027, 1, 19)).Should().BeTrue();

        invoice.ApplyStripeStatus(BillingInvoiceStatus.Paid, Now);
        invoice.IsOverdue(new DateOnly(2027, 1, 19)).Should().BeFalse();
    }

    [Fact]
    public void IsOverdue_NotForVoidOrUncollectible()
    {
        var voided = Invoice(30_600);
        voided.Void();
        var uncollectible = Invoice(30_600);
        uncollectible.ApplyStripeStatus(BillingInvoiceStatus.Uncollectible, Now);

        voided.IsOverdue(new DateOnly(2027, 3, 1)).Should().BeFalse();
        uncollectible.IsOverdue(new DateOnly(2027, 3, 1)).Should().BeFalse();
    }

    private static ClubBillingInvoice OpenInvoice()
    {
        var invoice = Invoice(30_600);
        invoice.AttachStripe("in_1", "CN-0001", "https://stripe.example.test/i/1", null);
        return invoice;
    }

    [Fact]
    public void ReadyEmail_OnceForAnOpenInvoiceWithAPage()
    {
        Invoice(30_600).NeedsReadyEmail.Should().BeFalse("it is not at Stripe yet");
        var invoice = OpenInvoice();
        invoice.NeedsReadyEmail.Should().BeTrue();

        invoice.MarkReadyEmailSent(Now, IssuedOn);

        invoice.NeedsReadyEmail.Should().BeFalse();
        invoice.DueReminder(IssuedOn).Should().BeNull("the ready email counts as today's reminder");
    }

    [Fact]
    public void DueReminder_BeforeOnAndWeeklyAfterTheDueDate()
    {
        var invoice = OpenInvoice();
        invoice.MarkReadyEmailSent(Now, IssuedOn);
        var due = invoice.DueOn;

        invoice.DueReminder(due.AddDays(-4)).Should().BeNull();
        invoice.DueReminder(due.AddDays(-3)).Should().Be(BillingReminderKind.DueSoon);
        invoice.MarkReminderSent(due.AddDays(-3));
        invoice.DueReminder(due.AddDays(-1)).Should().BeNull();
        invoice.DueReminder(due).Should().Be(BillingReminderKind.DueToday);
        invoice.MarkReminderSent(due);
        invoice.DueReminder(due.AddDays(6)).Should().BeNull();
        invoice.DueReminder(due.AddDays(7)).Should().Be(BillingReminderKind.Overdue);
        invoice.MarkReminderSent(due.AddDays(7));
        invoice.DueReminder(due.AddDays(13)).Should().BeNull();
        invoice.DueReminder(due.AddDays(15)).Should().Be(BillingReminderKind.Overdue, "a missed day sends the latest reminder once");
    }

    [Fact]
    public void DueReminder_NeverForPaidOrVoidedInvoices()
    {
        var paid = OpenInvoice();
        paid.MarkReadyEmailSent(Now, IssuedOn);
        paid.MarkPaidOutsideStripe(Now);
        paid.DueReminder(paid.DueOn).Should().BeNull();

        var voided = OpenInvoice();
        voided.MarkReadyEmailSent(Now, IssuedOn);
        voided.Void();
        voided.DueReminder(voided.DueOn).Should().BeNull();
    }

    [Fact]
    public void ShouldPauseModules_AfterTheGraceDays_UnlessAPaymentIsOnItsWay()
    {
        var invoice = OpenInvoice();
        var lastGraceDay = invoice.DueOn.AddDays(ClubBillingInvoice.PauseGraceDays);

        invoice.ShouldPauseModules(lastGraceDay).Should().BeFalse();
        invoice.ShouldPauseModules(lastGraceDay.AddDays(1)).Should().BeTrue();

        invoice.SetPaymentProcessing(true);
        invoice.ShouldPauseModules(lastGraceDay.AddDays(1)).Should().BeFalse("a SEPA debit takes days");
        invoice.SetPaymentProcessing(false);

        invoice.MarkModulesPaused(lastGraceDay.AddDays(1));
        invoice.HasPausedModules.Should().BeTrue();
        invoice.ShouldPauseModules(lastGraceDay.AddDays(2)).Should().BeFalse("paused once");

        invoice.ApplyStripeStatus(BillingInvoiceStatus.Paid, Now);
        invoice.HasPausedModules.Should().BeFalse();
    }

    [Fact]
    public void ShouldPauseModules_NeverForPendingOrVoidedInvoices()
    {
        var pending = Invoice(30_600);
        pending.ShouldPauseModules(pending.DueOn.AddDays(30)).Should().BeFalse("nobody could pay it");

        var voided = OpenInvoice();
        voided.Void();
        voided.ShouldPauseModules(voided.DueOn.AddDays(30)).Should().BeFalse();
    }

    [Fact]
    public void DueReminder_NotWhileAPaymentIsOnItsWay()
    {
        var invoice = OpenInvoice();
        invoice.MarkReadyEmailSent(Now, IssuedOn);
        invoice.SetPaymentProcessing(true);

        invoice.DueReminder(invoice.DueOn).Should().BeNull();
    }
}

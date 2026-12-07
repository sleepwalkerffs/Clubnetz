using System.Runtime.InteropServices;
using Bookennis.Domain.Base;
using Bookennis.Domain.Exceptions;

namespace Bookennis.Domain.Billing;

public enum BillingInvoiceKind
{
    /// <summary>A whole year (or the rest of the year the club starts in).</summary>
    Year = 0,

    /// <summary>Modules booked during the year, for the rest of it.</summary>
    Modules = 1,

    /// <summary>Courts booked during the year, for the rest of it.</summary>
    Courts = 2,
}

public enum BillingInvoiceStatus
{
    /// <summary>Not at Stripe yet (Stripe is not configured, or the job has not run): the operator invoices by hand.</summary>
    Pending = 0,

    /// <summary>Sent by Stripe, waiting for the money.</summary>
    Open = 1,

    Paid = 2,

    /// <summary>Taken back.</summary>
    Void = 3,

    /// <summary>Given up on (in Stripe).</summary>
    Uncollectible = 4,
}

public enum BillingLineKind
{
    /// <summary>Courts × (basis + modules). <see cref="BillingInvoiceLine.Modules"/>: the modules, <see cref="BillingInvoiceLine.PackageKeys"/>: the packages.</summary>
    Courts = 0,

    /// <summary>Members × price per member.</summary>
    Members = 1,

    /// <summary>Up to the minimum price.</summary>
    Minimum = 2,

    /// <summary>Only part of the year (negative). <see cref="BillingInvoiceLine.Months"/>: months billed.</summary>
    PartOfYear = 3,

    /// <summary>Discount of the first year (negative). <see cref="BillingInvoiceLine.Percent"/>.</summary>
    FirstYearDiscount = 4,

    /// <summary>Discount of the club (negative). <see cref="BillingInvoiceLine.Percent"/>.</summary>
    ClubDiscount = 5,

    /// <summary>Credit used (negative).</summary>
    Credit = 6,

    /// <summary>Modules booked during the year: courts × extra per court for <see cref="BillingInvoiceLine.Months"/> months.</summary>
    AddedModules = 7,

    /// <summary>Courts booked during the year for <see cref="BillingInvoiceLine.Months"/> months.</summary>
    AddedCourts = 8,

    /// <summary>More members than paid for in the year before (<see cref="BillingInvoiceLine.Year"/>).</summary>
    AddedMembers = 9,
}

/// <summary>One line of an invoice; the texts are written when the invoice is sent, in its language.</summary>
public record BillingInvoiceLine(
    BillingLineKind Kind,
    int Quantity,
    long UnitCents,
    long AmountCents,
    List<ClubModule>? Modules = null,
    List<string>? PackageKeys = null,
    int? Percent = null,
    int? Months = null,
    int? Year = null)
{
    public virtual bool Equals(BillingInvoiceLine? other)
        => other is not null && Kind == other.Kind && Quantity == other.Quantity && UnitCents == other.UnitCents && AmountCents == other.AmountCents
           && Percent == other.Percent && Months == other.Months && Year == other.Year
           && (Modules ?? []).SequenceEqual(other.Modules ?? []) && (PackageKeys ?? []).SequenceEqual(other.PackageKeys ?? []);

    public override int GetHashCode() => HashCode.Combine(Kind, Quantity, UnitCents, AmountCents, Percent, Months, Year);
}

/// <summary>
/// An invoice of the platform to a club (not to be confused with the invoices a club writes in its accounting). Its lines and total are
/// fixed when it is made; Stripe sends it and reports the payment.
/// </summary>
[Guid("9D4A6E2F-1B3C-4E7A-8F05-7C2E1D9B4A36")]
public class ClubBillingInvoice : TenantDomainEntity, IAggregateRoot
{
    public const int PaymentTermDays = 14;
    public const int MaxStripeIdLength = 255;
    public const int MaxUrlLength = 2000;

#pragma warning disable CS8618
    private ClubBillingInvoice() { }
#pragma warning restore CS8618

    public ClubBillingInvoice(int clubId, int subscriptionId, int priceListId, int year, BillingInvoiceKind kind, IReadOnlyList<BillingInvoiceLine> lines,
        string currency, DateOnly issuedOn, bool german)
    {
        ClubId = clubId;
        SubscriptionId = subscriptionId;
        PriceListId = priceListId;
        Year = year;
        Kind = kind;
        Lines = lines.ToList();
        TotalCents = Math.Max(0, Lines.Sum(l => l.AmountCents));
        Currency = currency;
        IssuedOn = issuedOn;
        DueOn = issuedOn.AddDays(PaymentTermDays);
        German = german;
        // Nothing to pay (a free year, or the credit covers it): settled right away, nothing goes to Stripe
        Status = TotalCents == 0 ? BillingInvoiceStatus.Paid : BillingInvoiceStatus.Pending;
    }

    public int SubscriptionId { get; private set; }
    public int PriceListId { get; private set; }
    public int Year { get; private set; }
    public BillingInvoiceKind Kind { get; private set; }
    public List<BillingInvoiceLine> Lines { get; private set; } = [];
    public long TotalCents { get; private set; }
    public string Currency { get; private set; }
    public DateOnly IssuedOn { get; private set; }
    public DateOnly DueOn { get; private set; }

    /// <summary>Language of the lines at Stripe.</summary>
    public bool German { get; private set; }

    public BillingInvoiceStatus Status { get; private set; }
    public string? StripeInvoiceId { get; private set; }
    public string? Number { get; private set; }
    public string? HostedUrl { get; private set; }
    public string? PdfUrl { get; private set; }
    public DateTimeOffset? PaidAt { get; private set; }

    /// <summary>The platform administrator marked it paid (e.g. a bank transfer outside Stripe).</summary>
    public bool PaidOutsideStripe { get; private set; }

    public bool IsSettled => Status is BillingInvoiceStatus.Paid or BillingInvoiceStatus.Void or BillingInvoiceStatus.Uncollectible;

    public bool IsOverdue(DateOnly today) => Status is BillingInvoiceStatus.Pending or BillingInvoiceStatus.Open && DueOn < today;

    /// <summary>Stripe made the invoice. Repeating it with the same id changes nothing but the links.</summary>
    public void AttachStripe(string stripeInvoiceId, string? number, string? hostedUrl, string? pdfUrl)
    {
        StripeInvoiceId = stripeInvoiceId;
        Number = number ?? Number;
        HostedUrl = hostedUrl ?? HostedUrl;
        PdfUrl = pdfUrl ?? PdfUrl;
        if (Status == BillingInvoiceStatus.Pending)
            Status = BillingInvoiceStatus.Open;
    }

    /// <summary>What Stripe says. Repeating is a no-op; a settled invoice only changes to paid (money that arrived late).</summary>
    public void ApplyStripeStatus(BillingInvoiceStatus status, DateTimeOffset now)
    {
        if (status == Status || status == BillingInvoiceStatus.Pending)
            return;
        if (Status == BillingInvoiceStatus.Paid)
            return;

        if (status == BillingInvoiceStatus.Paid)
            PaidAt = now;
        Status = status;
    }

    public void MarkPaidOutsideStripe(DateTimeOffset now)
    {
        if (Status is not (BillingInvoiceStatus.Pending or BillingInvoiceStatus.Open or BillingInvoiceStatus.Uncollectible))
            throw new PreconditionException(BillingErrorCode.BillingInvoiceInvalidStatus, "The invoice can't be marked as paid.");
        Status = BillingInvoiceStatus.Paid;
        PaidAt = now;
        PaidOutsideStripe = true;
    }

    public void Void()
    {
        if (Status is not (BillingInvoiceStatus.Pending or BillingInvoiceStatus.Open or BillingInvoiceStatus.Uncollectible))
            throw new PreconditionException(BillingErrorCode.BillingInvoiceInvalidStatus, "Only an unpaid invoice can be voided.");
        Status = BillingInvoiceStatus.Void;
    }
}

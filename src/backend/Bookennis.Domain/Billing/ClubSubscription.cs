using System.Net.Mail;
using System.Runtime.InteropServices;
using Bookennis.Domain.Base;
using Bookennis.Domain.Exceptions;

namespace Bookennis.Domain.Billing;

public enum SubscriptionStatus
{
    /// <summary>Renewed every January.</summary>
    Active = 0,

    /// <summary>Not renewed: the modules run until the end of the last year paid for.</summary>
    Cancelled = 1,
}

/// <summary>Who gets the invoices of a club.</summary>
public record BillingContact(string Name, string Email, string Street, string ZipCode, string City, string CountryCode, string? VatId)
{
    public const int MaxLength = 200;

    public static BillingContact Create(string? name, string? email, string? street, string? zipCode, string? city, string? countryCode, string? vatId)
    {
        static string Clean(string? value) => value?.Trim() ?? "";
        var contact = new BillingContact(Clean(name), Clean(email), Clean(street), Clean(zipCode), Clean(city), Clean(countryCode).ToUpperInvariant(),
            string.IsNullOrWhiteSpace(vatId) ? null : vatId.Trim());

        if (contact.Name.Length == 0 || contact.Street.Length == 0 || contact.ZipCode.Length == 0 || contact.City.Length == 0
            || contact.CountryCode.Length != 2 || !contact.CountryCode.All(char.IsAsciiLetterUpper)
            || new[] { contact.Name, contact.Email, contact.Street, contact.ZipCode, contact.City, contact.VatId ?? "" }.Any(v => v.Length > MaxLength)
            || !IsEmail(contact.Email))
        {
            throw new PreconditionException(BillingErrorCode.BillingInvalidAddress, "Name, email and address are needed for the invoices.");
        }

        return contact;
    }

    private static bool IsEmail(string value)
        => !value.Any(c => char.IsWhiteSpace(c) || c is ',' or ';' or '<' or '>')
           && MailAddress.TryCreate(value, out var address) && address.Address == value;
}

/// <summary>
/// What a club pays for: the basis for <see cref="PaidCourts"/> courts and <see cref="PaidMembers"/> members plus <see cref="Modules"/>,
/// one calendar year at a time. One per club. Prices come from the price list version <see cref="PriceListId"/>, kept until
/// <see cref="GuaranteedUntilYear"/>. Each January the subscription is billed again for the new year (unless it is cancelled):
/// the courts the club has then, and the most members it had in the year before.
/// </summary>
[Guid("2C7E9A13-6F4B-4D8E-A1B5-3E9F0C2D7A64")]
public class ClubSubscription : TenantDomainEntity, IAggregateRoot
{
    public const int MaxYearsAhead = 3;

#pragma warning disable CS8618
    private ClubSubscription() { }
#pragma warning restore CS8618

    public ClubSubscription(int clubId, BillingPriceList priceList, int startYear, IEnumerable<ClubModule> modules, BillingContact contact,
        int discountPercent, int? firstYearDiscountPercent)
    {
        ClubId = clubId;
        StartYear = startYear;
        UsePriceList(priceList, startYear);
        Modules = ClubModules.Normalize(modules);
        Contact = contact;
        SetDiscount(discountPercent);
        SetFirstYearDiscount(firstYearDiscountPercent);
        Status = SubscriptionStatus.Active;
    }

    public int PriceListId { get; private set; }

    /// <summary>The first year that is paid for.</summary>
    public int StartYear { get; private set; }

    /// <summary>The price list stays until the end of this year.</summary>
    public int GuaranteedUntilYear { get; private set; }

    /// <summary>The modules booked (for the next renewal too). A module taken off stays until the end of the year paid for.</summary>
    public List<ClubModule> Modules { get; private set; } = [];

    /// <summary>The last year that was billed; 0 = nothing billed yet (e.g. a founding club that starts paying next year).</summary>
    public int PaidYear { get; private set; }

    /// <summary>The first day of <see cref="PaidYear"/> that was billed: 1 January, or the day the subscription started or came back.</summary>
    public DateOnly? BilledFrom { get; private set; }

    /// <summary>The courts paid for in <see cref="PaidYear"/>: the club can't have more until it books more.</summary>
    public int PaidCourts { get; private set; }

    /// <summary>The members paid for in <see cref="PaidYear"/>.</summary>
    public int PaidMembers { get; private set; }

    /// <summary>Discount of the club on every invoice (e.g. a founding club), percent.</summary>
    public int DiscountPercent { get; private set; }

    /// <summary>
    /// The discount of the first year for this club, percent, set by the platform administrator; <c>null</c>: the one of the price list
    /// (<see cref="BillingPriceList.FirstYearDiscountPercent"/>), 0: none.
    /// </summary>
    public int? FirstYearDiscountPercent { get; private set; }

    /// <summary>The discount of the first year (<see cref="StartYear"/>) with <paramref name="priceList"/>, percent.</summary>
    public int FirstYearDiscountWith(BillingPriceList priceList) => FirstYearDiscountPercent ?? priceList.FirstYearDiscountPercent;

    /// <summary>Credit (e.g. for a club that was recommended) taken off the next invoices.</summary>
    public long CreditCents { get; private set; }

    public BillingContact Contact { get; private set; }

    public string? StripeCustomerId { get; private set; }

    public SubscriptionStatus Status { get; private set; }
    public DateTimeOffset? CancelledAt { get; private set; }

    public bool IsActive => Status == SubscriptionStatus.Active;

    /// <summary>The year is paid for: the court limit applies and the purchased modules run.</summary>
    public bool CoversYear(int year) => PaidYear >= year && year >= StartYear;

    /// <summary>The last day of the purchased modules.</summary>
    public DateOnly PaidUntil => new(Math.Max(PaidYear, StartYear - 1), 12, 31);

    public void UsePriceList(BillingPriceList priceList, int fromYear)
    {
        PriceListId = priceList.Id;
        GuaranteedUntilYear = fromYear + priceList.PriceGuaranteeYears - 1;
    }

    /// <summary>The price list must be replaced by the one valid then before <paramref name="year"/> is billed.</summary>
    public bool NeedsNewPriceList(int year) => year > GuaranteedUntilYear;

    public void SetContact(BillingContact contact) => Contact = contact;

    public void SetStripeCustomer(string customerId) => StripeCustomerId = customerId;

    public void SetDiscount(int percent)
    {
        BillingPriceList.EnsurePercent(percent);
        DiscountPercent = percent;
    }

    private void SetFirstYearDiscount(int? percent)
    {
        if (percent is { } value)
            BillingPriceList.EnsurePercent(value);
        FirstYearDiscountPercent = percent;
    }

    public void SetTerms(int discountPercent, int? firstYearDiscountPercent, long creditCents, int guaranteedUntilYear)
    {
        SetDiscount(discountPercent);
        if (creditCents is < 0 or > BillingPriceList.MaxPriceCents)
            throw new PreconditionException(BillingErrorCode.BillingInvalidCredit, "Invalid credit.");
        if (guaranteedUntilYear < StartYear - 1 || guaranteedUntilYear > StartYear + 20)
            throw new PreconditionException(BillingErrorCode.BillingInvalidStartYear, "Invalid year of the price guarantee.");

        SetFirstYearDiscount(firstYearDiscountPercent);
        CreditCents = creditCents;
        GuaranteedUntilYear = guaranteedUntilYear;
    }

    /// <summary>The platform administrator corrects what was paid for (e.g. courts agreed by email).</summary>
    public void SetPaid(int courts, int members)
    {
        BillingCalculator.EnsureCounts(courts, members);
        PaidCourts = courts;
        PaidMembers = members;
    }

    public void AddModules(IEnumerable<ClubModule> modules) => Modules = ClubModules.Normalize(Modules.Concat(modules));

    public void RemoveModule(ClubModule module)
    {
        if (!Modules.Contains(module))
            throw new PreconditionException(BillingErrorCode.BillingModuleNotBooked, "The module is not booked.");
        Modules = Modules.Where(m => m != module).ToList();
    }

    public void AddCourts(int courts)
    {
        BillingCalculator.EnsureCounts(PaidCourts + courts, PaidMembers);
        if (courts < 1)
            throw new PreconditionException(BillingErrorCode.BillingInvalidCourtCount, [BillingCalculator.MaxCourts.ToString()], "Invalid number of courts.");
        PaidCourts += courts;
    }

    /// <summary>The year is billed from <paramref name="from"/> (1 January when left out) with these courts and members.</summary>
    public void MarkBilled(int year, int courts, int members, DateOnly? from = null)
    {
        BillingCalculator.EnsureCounts(courts, members);
        if (from is { } day && day.Year != year)
            throw new PreconditionException(BillingErrorCode.BillingInvalidStartYear, "The first billed day is not in the billed year.");
        PaidYear = year;
        PaidCourts = courts;
        PaidMembers = members;
        BilledFrom = from ?? new DateOnly(year, 1, 1);
    }

    /// <summary>Gives back credit an invoice used (the invoice was voided).</summary>
    public void ReturnCredit(long cents) => CreditCents += Math.Max(0, cents);

    /// <summary>Takes up to <paramref name="cents"/> of the credit and returns what was taken.</summary>
    public long UseCredit(long cents)
    {
        var used = Math.Clamp(cents, 0, CreditCents);
        CreditCents -= used;
        return used;
    }

    public void Cancel(DateTimeOffset now)
    {
        if (Status == SubscriptionStatus.Cancelled)
            return;
        Status = SubscriptionStatus.Cancelled;
        CancelledAt = now;
    }

    public void Resume()
    {
        Status = SubscriptionStatus.Active;
        CancelledAt = null;
    }
}

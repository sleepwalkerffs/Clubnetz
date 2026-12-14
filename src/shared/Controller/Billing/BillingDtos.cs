namespace Bookennis.Shared.Controller.Billing;

/// <summary>Keep in sync with <c>Bookennis.Domain.Billing.ClubModule</c> (same values).</summary>
public enum ClubModule
{
    Statistics = 0,
    SubscriptionPlanner = 1,
    Clubhouse = 2,
    MemberManagement = 3,
    OnlinePayments = 4,
    Accounting = 5,

    /// <summary>The basis itself: only grants use it, it is never booked or priced on its own (see <see cref="ClubModuleInfo.All"/>).</summary>
    Basis = 6,
}

/// <summary>Keep in sync with <c>Bookennis.Domain.Billing.ModuleTier</c>.</summary>
public enum ModuleTier
{
    Standard = 0,
    Premium = 1,
}

/// <summary>Keep in sync with <c>Bookennis.Domain.Billing.ModuleGrantSource</c>.</summary>
public enum ModuleGrantSource
{
    Purchased = 0,
    Granted = 1,
    Founding = 2,
    Legacy = 3,
    Demo = 4,
    Trial = 5,
}

/// <summary>Keep in sync with <c>Bookennis.Domain.Billing.SubscriptionStatus</c>.</summary>
public enum SubscriptionStatus
{
    Active = 0,
    Cancelled = 1,
}

/// <summary>Keep in sync with <c>Bookennis.Domain.Billing.BillingInvoiceKind</c>.</summary>
public enum BillingInvoiceKind
{
    Year = 0,
    Modules = 1,
    Courts = 2,
}

/// <summary>Keep in sync with <c>Bookennis.Domain.Billing.BillingInvoiceStatus</c>.</summary>
public enum BillingInvoiceStatus
{
    Pending = 0,
    Open = 1,
    Paid = 2,
    Void = 3,
    Uncollectible = 4,
}

/// <summary>Keep in sync with <c>Bookennis.Domain.Billing.BillingLineKind</c>.</summary>
public enum BillingLineKind
{
    Courts = 0,
    Members = 1,
    License = 2,
    PartOfYear = 3,
    FirstYearDiscount = 4,
    ClubDiscount = 5,
    Credit = 6,
    AddedModules = 7,
    AddedCourts = 8,
    AddedMembers = 9,
    Modules = 10,
}

public static class ClubModuleInfo
{
    /// <summary>The modules a club can book (prices, packages, pickers): every value but <see cref="ClubModule.Basis"/>.</summary>
    public static readonly IReadOnlyList<ClubModule> All = Enum.GetValues<ClubModule>().Where(m => m != ClubModule.Basis).ToList();

    /// <summary>What a grant can give, the basis first (the order of the per-module lists).</summary>
    public static readonly IReadOnlyList<ClubModule> Grantable = [ClubModule.Basis, .. All];

    public static ModuleTier Tier(this ClubModule module) => module switch
    {
        ClubModule.Statistics or ClubModule.SubscriptionPlanner or ClubModule.Clubhouse => ModuleTier.Standard,
        _ => ModuleTier.Premium,
    };
}

public record ModulePriceDto
{
    public ClubModule Module { get; set; }
    public long PerCourtCents { get; set; }
}

/// <summary>The basis costs <see cref="PerCourtCents"/> for every court from <see cref="FromCourt"/> on, until the next tier starts.</summary>
public record CourtTierDto
{
    public int FromCourt { get; set; } = 1;
    public long PerCourtCents { get; set; }
}

public record BillingPackageDto
{
    /// <summary>Lower case letters, digits and dashes; stays the same across versions of the price list.</summary>
    public string Key { get; set; } = "";
    public string NameEn { get; set; } = "";
    public string NameDe { get; set; } = "";
    public List<ClubModule> Modules { get; set; } = [];
    public long PerCourtCents { get; set; }
    public int SortOrder { get; set; }
}

/// <summary>One version of the prices of the platform (gross incl. VAT, cents).</summary>
public record PriceListDto
{
    public int Id { get; set; }
    public DateOnly ValidFrom { get; set; }
    public string Currency { get; set; } = "eur";
    public long LicenseCents { get; set; }

    /// <summary>Sorted, the first starts at court 1.</summary>
    public List<CourtTierDto> CourtTiers { get; set; } = [];
    public long PerMemberCents { get; set; }
    public int FirstYearDiscountPercent { get; set; }
    public int PriceGuaranteeYears { get; set; }
    public List<ModulePriceDto> ModulePrices { get; set; } = [];
    public List<BillingPackageDto> Packages { get; set; } = [];

    /// <summary>The version that is valid today.</summary>
    public bool IsCurrent { get; set; }

    /// <summary>Subscriptions or invoices use it: it can't be changed or deleted any more (admin only, otherwise <c>false</c>).</summary>
    public bool IsInUse { get; set; }
}

public record SavePriceListModel
{
    public DateOnly ValidFrom { get; set; }
    public long LicenseCents { get; set; }
    public List<CourtTierDto> CourtTiers { get; set; } = [];
    public long PerMemberCents { get; set; }
    public int FirstYearDiscountPercent { get; set; }
    public int PriceGuaranteeYears { get; set; } = 3;
    public List<ModulePriceDto> ModulePrices { get; set; } = [];
    public List<BillingPackageDto> Packages { get; set; } = [];
}

/// <summary>What a year costs for some courts, members and modules (the price calculator).</summary>
public record PriceQuoteRequest
{
    public int Courts { get; set; }
    public int Members { get; set; }
    public List<ClubModule> Modules { get; set; } = [];
}

public record PriceQuoteResult
{
    public string Currency { get; set; } = "eur";
    public int Courts { get; set; }
    public int Members { get; set; }

    public long LicenseCents { get; set; }

    /// <summary>The basis of the courts, tier by tier (tiers without a court are left out).</summary>
    public List<CourtTierShareDto> CourtTiers { get; set; } = [];
    public long CourtsCents { get; set; }

    /// <summary>The modules per court (packages and single modules).</summary>
    public long ModulesPerCourtCents { get; set; }

    /// <summary>Courts × <see cref="ModulesPerCourtCents"/>.</summary>
    public long ModulesCents { get; set; }
    public long MembersCents { get; set; }

    /// <summary>A year at list price.</summary>
    public long YearCents { get; set; }

    /// <summary>The first year with the discount of the price list (from January).</summary>
    public long FirstYearCents { get; set; }
    public int FirstYearDiscountPercent { get; set; }

    /// <summary>The cheapest packages for the modules asked for.</summary>
    public List<string> PackageKeys { get; set; } = [];
    public List<ClubModule> SingleModules { get; set; } = [];

    /// <summary>Everything that is included (a package may bring more than was asked for).</summary>
    public List<ClubModule> Modules { get; set; } = [];
}

/// <summary>The courts of one tier in a quote.</summary>
public record CourtTierShareDto
{
    public int FromCourt { get; set; }
    public int ToCourt { get; set; }
    public int Courts { get; set; }
    public long PerCourtCents { get; set; }
    public long AmountCents { get; set; }
}

/// <summary>The price list that is valid today, for the public price page.</summary>
public record BillingCatalogDto
{
    public PriceListDto? PriceList { get; set; }
}

public record ModuleGrantDto
{
    public int Id { get; set; }
    public ClubModule Module { get; set; }
    public ModuleGrantSource Source { get; set; }
    public DateOnly ValidFrom { get; set; }
    public DateOnly? ValidUntil { get; set; }
    public string? Note { get; set; }
    public bool IsActive { get; set; }

    /// <summary>Not a purchase: the platform administrator can end it or change its end.</summary>
    public bool IsFree { get; set; }

    /// <summary>Ended on or before its first day, so it never gave anything: shown as revoked on <see cref="RevokedOn"/>.</summary>
    public bool IsRevoked { get; set; }

    /// <summary>The day it was revoked (the day it was last changed), for <see cref="IsRevoked"/> grants.</summary>
    public DateOnly? RevokedOn { get; set; }
}

/// <summary>The platform administrator moves the last day of a free grant (<c>null</c> = no end; the day before its start revokes it).</summary>
public record ChangeGrantEndModel
{
    public DateOnly? ValidUntil { get; set; }
}

public record BillingContactDto
{
    public string Name { get; set; } = "";
    public string Email { get; set; } = "";
    public string Street { get; set; } = "";
    public string ZipCode { get; set; } = "";
    public string City { get; set; } = "";

    /// <summary>ISO 3166 alpha-2, e.g. "AT".</summary>
    public string CountryCode { get; set; } = "AT";
    public string? VatId { get; set; }
}

public record SubscriptionDto
{
    public SubscriptionStatus Status { get; set; }
    public int StartYear { get; set; }
    public int PaidYear { get; set; }
    public int PaidCourts { get; set; }
    public int PaidMembers { get; set; }
    public List<ClubModule> Modules { get; set; } = [];
    public int DiscountPercent { get; set; }

    /// <summary>The first-year discount set for the club; <c>null</c>: the one of the price list.</summary>
    public int? FirstYearDiscountPercent { get; set; }
    public long CreditCents { get; set; }
    public int GuaranteedUntilYear { get; set; }
    public int PriceListId { get; set; }
    public BillingContactDto Contact { get; set; } = new();

    /// <summary>The last day of the purchased modules.</summary>
    public DateOnly PaidUntil { get; set; }

    /// <summary>The courts can't exceed <see cref="PaidCourts"/> this year.</summary>
    public bool HasCourtLimit { get; set; }

    /// <summary>What next year would cost with the courts of today and the most members of this year (before discounts and credit).</summary>
    public PriceQuoteResult? NextYear { get; set; }
}

public record BillingInvoiceLineDto
{
    public BillingLineKind Kind { get; set; }
    public int Quantity { get; set; }
    public long UnitCents { get; set; }
    public long AmountCents { get; set; }
    public List<ClubModule> Modules { get; set; } = [];
    public List<string> PackageKeys { get; set; } = [];
    public int? Percent { get; set; }
    public int? Months { get; set; }
    public int? Year { get; set; }

    /// <summary>The first court of a court tier line.</summary>
    public int? FromCourt { get; set; }
}

public record BillingInvoiceDto
{
    public int Id { get; set; }
    public int Year { get; set; }
    public BillingInvoiceKind Kind { get; set; }
    public BillingInvoiceStatus Status { get; set; }
    public long TotalCents { get; set; }
    public string Currency { get; set; } = "eur";
    public DateOnly IssuedOn { get; set; }
    public DateOnly DueOn { get; set; }
    public DateTimeOffset? PaidAt { get; set; }
    public string? Number { get; set; }

    /// <summary>Stripe's page to pay the invoice (card, SEPA debit, bank transfer).</summary>
    public string? HostedUrl { get; set; }
    public string? PdfUrl { get; set; }
    public bool IsOverdue { get; set; }
    public bool PaidOutsideStripe { get; set; }

    /// <summary>A payment is on its way at Stripe (e.g. a SEPA debit): the modules are not paused meanwhile.</summary>
    public bool PaymentProcessing { get; set; }

    /// <summary>The booked modules are paused because the invoice was not paid (they come back when it is).</summary>
    public bool ModulesPaused { get; set; }

    /// <summary>The day the modules were paused.</summary>
    public DateOnly? ModulesPausedOn { get; set; }

    public List<BillingInvoiceLineDto> Lines { get; set; } = [];
}

/// <summary>The billing page of a club (club admins) and the billing part of the admin panel.</summary>
public record ClubBillingDto
{
    /// <summary>Invoices are sent by Stripe; otherwise they wait for the operator.</summary>
    public bool IsStripeConfigured { get; set; }

    /// <summary>The modules the club has today (none without the basis).</summary>
    public List<ClubModule> ActiveModules { get; set; } = [];

    /// <summary>The basis is active today. Without it the club is locked until the subscription starts.</summary>
    public bool HasBasis { get; set; }

    /// <summary>Today in the club's time zone (the dates of the grants are club days).</summary>
    public DateOnly Today { get; set; }

    /// <summary>Grants that are running or start later (the admin panel gets the ended ones too).</summary>
    public List<ModuleGrantDto> Grants { get; set; } = [];

    public SubscriptionDto? Subscription { get; set; }
    public List<BillingInvoiceDto> Invoices { get; set; } = [];

    public int Courts { get; set; }
    public int RegisteredMembers { get; set; }

    /// <summary>The most registered members so far this year (what the next renewal charges).</summary>
    public int PeakMembersThisYear { get; set; }

    /// <summary>The prices the club pays: its subscription's price list, otherwise the one valid today.</summary>
    public PriceListDto? PriceList { get; set; }
}

/// <summary>What a change would cost before the club admin confirms it.</summary>
public record BillingPreviewDto
{
    public string Currency { get; set; } = "eur";
    public int Year { get; set; }
    public List<BillingInvoiceLineDto> Lines { get; set; } = [];
    public long TotalCents { get; set; }

    /// <summary>The modules the club will have (packages may add some).</summary>
    public List<ClubModule> Modules { get; set; } = [];

    /// <summary>The packages of <see cref="Modules"/> (the cheapest selection): their names stand for their modules.</summary>
    public List<string> PackageKeys { get; set; } = [];

    /// <summary>The courts and registered members the change is billed for.</summary>
    public int Courts { get; set; }
    public int Members { get; set; }

    /// <summary>
    /// Starting a subscription: what a whole year costs from 1 January of <see cref="NextYear"/> (list price with the courts and members of
    /// today, without the first year discount; the club's discount and credit come off the invoice).
    /// </summary>
    public long? NextYearCents { get; set; }
    public int NextYear { get; set; }
}

/// <summary>
/// What the club admin has to know about the billing on My Club: whether the club is active, and the invoices that are not paid yet (open
/// at Stripe, with the page to pay them).
/// </summary>
public record ClubBillingStatusDto
{
    public bool HasBasis { get; set; }

    /// <summary>The last day of the basis when it ends (a trial), <c>null</c> without an end or without a basis.</summary>
    public DateOnly? BasisUntil { get; set; }

    /// <summary>The basis runs on a trial (no subscription yet).</summary>
    public bool IsTrial { get; set; }

    public List<BillingInvoiceDto> OpenInvoices { get; set; } = [];
}

/// <summary>
/// Asks what a change would cost: <see cref="BillingInvoiceKind.Year"/> = starting a subscription with <see cref="Modules"/>,
/// <see cref="BillingInvoiceKind.Modules"/> = adding <see cref="Modules"/>, <see cref="BillingInvoiceKind.Courts"/> = adding <see cref="Courts"/>.
/// </summary>
public record BillingPreviewModel
{
    public BillingInvoiceKind Kind { get; set; }
    public List<ClubModule> Modules { get; set; } = [];
    public int Courts { get; set; }
}

public record StartSubscriptionModel
{
    public List<ClubModule> Modules { get; set; } = [];
    public BillingContactDto Contact { get; set; } = new();
}

public record AddModulesModel
{
    public List<ClubModule> Modules { get; set; } = [];
}

public record AddCourtsModel
{
    public int Courts { get; set; } = 1;
}

/// <summary>The platform administrator starts billing a club, e.g. a founding club that pays from next year at a discount.</summary>
public record AdminStartSubscriptionModel
{
    public List<ClubModule> Modules { get; set; } = [];
    public BillingContactDto Contact { get; set; } = new();
    public int StartYear { get; set; }
    public int DiscountPercent { get; set; }

    /// <summary>The first-year discount for this club; <c>null</c>: the one of the price list, 0: none.</summary>
    public int? FirstYearDiscountPercent { get; set; }
}

public record UpdateSubscriptionTermsModel
{
    public int DiscountPercent { get; set; }

    /// <summary>The first-year discount for this club; <c>null</c>: the one of the price list, 0: none.</summary>
    public int? FirstYearDiscountPercent { get; set; }
    public long CreditCents { get; set; }
    public int GuaranteedUntilYear { get; set; }
    public int PaidCourts { get; set; }
    public int PaidMembers { get; set; }
}

public record GrantModulesModel
{
    public List<ClubModule> Modules { get; set; } = [];
    public ModuleGrantSource Source { get; set; } = ModuleGrantSource.Granted;
    public DateOnly ValidFrom { get; set; }
    public DateOnly? ValidUntil { get; set; }
    public string? Note { get; set; }
}

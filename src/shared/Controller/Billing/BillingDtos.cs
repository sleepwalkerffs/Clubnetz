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
    Minimum = 2,
    PartOfYear = 3,
    FirstYearDiscount = 4,
    ClubDiscount = 5,
    Credit = 6,
    AddedModules = 7,
    AddedCourts = 8,
    AddedMembers = 9,
}

public static class ClubModuleInfo
{
    public static readonly IReadOnlyList<ClubModule> All = Enum.GetValues<ClubModule>();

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

/// <summary>One version of the prices of the platform (net, cents).</summary>
public record PriceListDto
{
    public int Id { get; set; }
    public DateOnly ValidFrom { get; set; }
    public string Currency { get; set; } = "eur";
    public long BasePerCourtCents { get; set; }
    public long PerMemberCents { get; set; }
    public long MinimumCents { get; set; }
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
    public long BasePerCourtCents { get; set; }
    public long PerMemberCents { get; set; }
    public long MinimumCents { get; set; }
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

    /// <summary>Basis + modules per court and year.</summary>
    public long RatePerCourtCents { get; set; }
    public long CourtsCents { get; set; }
    public long MembersCents { get; set; }

    /// <summary>Added to reach the minimum price.</summary>
    public long MinimumTopUpCents { get; set; }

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
    public bool FirstYearDiscount { get; set; }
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
    public List<BillingInvoiceLineDto> Lines { get; set; } = [];
}

/// <summary>The billing page of a club (club admins) and the billing part of the admin panel.</summary>
public record ClubBillingDto
{
    /// <summary>Invoices are sent by Stripe; otherwise they wait for the operator.</summary>
    public bool IsStripeConfigured { get; set; }

    /// <summary>The modules the club has today.</summary>
    public List<ClubModule> ActiveModules { get; set; } = [];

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
    public bool FirstYearDiscount { get; set; } = true;
}

public record UpdateSubscriptionTermsModel
{
    public int DiscountPercent { get; set; }
    public bool FirstYearDiscount { get; set; }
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

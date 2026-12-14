namespace Bookennis.Domain.Billing;

/// <summary>
/// The rules of modules, prices and the club's subscription that are broken by invalid input. The names are the error codes the client
/// localizes (<c>BackendErrorCodeLocale</c>), so never rename or renumber them.
/// </summary>
public enum BillingErrorCode
{
    /// <summary>The club has not booked the module this page or action belongs to. Details: the module.</summary>
    ClubModuleNotIncluded = 0,

    BillingUnknownModule = 1,

    /// <summary>The last day of a grant is before its first day.</summary>
    BillingGrantInvalidPeriod = 2,

    /// <summary>Details: the maximum length.</summary>
    BillingNoteTooLong = 3,

    /// <summary>A price is negative or too high.</summary>
    BillingInvalidPrice = 4,

    /// <summary>A percentage is not between 0 and 100.</summary>
    BillingInvalidPercent = 5,

    /// <summary>A package needs a key, a name in both languages and at least two modules.</summary>
    BillingInvalidPackage = 6,

    /// <summary>Two packages of a price list have the same key. Details: the key.</summary>
    BillingDuplicatePackage = 7,

    /// <summary>The price list is in use (subscriptions or invoices refer to it): make a new version instead.</summary>
    BillingPriceListInUse = 8,

    /// <summary>There is no price list that is valid today.</summary>
    BillingNoPriceList = 9,

    /// <summary>A price list with this first day exists already.</summary>
    BillingPriceListDateTaken = 10,

    BillingInvalidCourtCount = 11,
    BillingInvalidMemberCount = 12,

    /// <summary>The club has a subscription already.</summary>
    BillingSubscriptionExists = 13,

    /// <summary>The club has no subscription (or it was cancelled).</summary>
    BillingNoSubscription = 14,

    /// <summary>Name, email and address are needed for the invoices.</summary>
    BillingInvalidAddress = 15,

    /// <summary>All modules asked for are booked already.</summary>
    BillingNothingToAdd = 16,

    /// <summary>
    /// The club has as many courts as it paid for. Details: the courts paid for. The club admin books more courts on the billing page.
    /// </summary>
    BillingCourtLimitReached = 17,

    /// <summary>The invoice can't change to this status any more (e.g. a paid invoice can't be voided).</summary>
    BillingInvoiceInvalidStatus = 18,

    /// <summary>The year a subscription starts in is in the past or too far in the future.</summary>
    BillingInvalidStartYear = 19,

    BillingInvalidCredit = 20,

    /// <summary>The module is not booked for next year.</summary>
    BillingModuleNotBooked = 21,

    /// <summary>
    /// The module is given for free already in that period: change the end of that grant instead. Details: the module, the last day of
    /// the grant in the way (ISO date, empty when it has no end).
    /// </summary>
    BillingGrantOverlapsFreeGrant = 22,

    /// <summary>The module is booked in that period: a free grant can only start after it. Details: the module, the last paid day (ISO date).</summary>
    BillingGrantOverlapsPurchase = 23,

    /// <summary>Only free grants can be changed by hand; purchases follow the subscription.</summary>
    BillingGrantNotFree = 24,

    /// <summary>The club has no active basis (trial over, nothing booked): it is locked until its admin starts the subscription.</summary>
    ClubBasisNotIncluded = 25,

    /// <summary>
    /// An unpaid invoice keeps the booked modules paused: more modules or courts are only booked after it is paid. Details: year and number
    /// of the invoice (empty without a number).
    /// </summary>
    BillingPausedInvoiceUnpaid = 26,

    /// <summary>The Stripe tax rate (<c>Billing__TaxRateId</c>) is not an active inclusive rate: no invoice is sent until it is replaced.</summary>
    BillingTaxRateNotInclusive = 27,

    /// <summary>The court prices need a first tier from court 1, then tiers that start at later courts. Details: the maximum number of tiers.</summary>
    BillingInvalidCourtTiers = 28,
}

using Bookennis.Domain.Base;
using Bookennis.Domain.Exceptions;

namespace Bookennis.Domain.Accounting;

/// <summary>
/// The accounting of a club is switched on by setting it up: no row = not set up. Holds what applies to every fiscal year.
/// </summary>
public class AccountingSettings : TenantDomainEntity, IAggregateRoot
{
    private AccountingSettings() { }

    public AccountingSettings(int clubId, int fiscalYearStartMonth)
    {
        if (fiscalYearStartMonth is < 1 or > 12)
            throw new PreconditionException(AccountingErrorCode.AccountingFiscalYearStartInvalid, "The first month of the fiscal year is 1-12.");

        ClubId = clubId;
        FiscalYearStartMonth = fiscalYearStartMonth;
    }

    /// <summary>The month every fiscal year starts with (1 = January: the fiscal year is the calendar year). Fixed once set up.</summary>
    public int FiscalYearStartMonth { get; private set; }

    /// <summary>Where the automatic entries put money paid online (the Stripe balance of the club).</summary>
    public int? OnlineMoneyAccountId { get; private set; }

    /// <summary>Where they put bank transfers and where Stripe pays out to.</summary>
    public int? BankMoneyAccountId { get; private set; }

    /// <summary>Where they put cash (membership fees paid in cash, the cash of the clubhouse).</summary>
    public int? CashMoneyAccountId { get; private set; }

    /// <summary>Where they put card payments of the clubhouse (the card terminal or SumUp account of the club).</summary>
    public int? CardMoneyAccountId { get; private set; }

    /// <summary>The automatic entries get German texts ("Mitgliedsbeitrag ..."), else English: the language of who set them up.</summary>
    public bool GermanTexts { get; private set; } = true;

    /// <summary>The money accounts of the automatic entries (checked by the caller: of the club).</summary>
    public void SetAutomationAccounts(int? online, int? bank, int? cash, int? card, bool germanTexts)
    {
        GermanTexts = germanTexts;
        OnlineMoneyAccountId = online;
        BankMoneyAccountId = bank;
        CashMoneyAccountId = cash;
        CardMoneyAccountId = card;
    }

    /// <summary>The tax limits as the treasurer changed them; <c>null</c> = the defaults of the country (<see cref="TaxLimitDefaults"/>), also when they change.</summary>
    public List<TaxLimit>? TaxLimits { get; private set; }

    /// <summary>Days and hours entered by hand for limits like the canteen days.</summary>
    public List<TaxLimitValue> TaxLimitValues { get; private set; } = [];

    /// <summary>The treasurer has seen the hint to check the tax sphere of the canteen.</summary>
    public bool CanteenHintDismissed { get; private set; }

    /// <summary>The club charges VAT: rates on categories, entries and invoices, and the VAT report.</summary>
    public bool ChargesVat { get; private set; }

    /// <summary>The treasurer lets an AI model read receipts (opt-in: the file leaves the server).</summary>
    public bool ReadsReceipts { get; private set; }

    /// <summary>The numbers the tax adviser has at DATEV, for the export.</summary>
    public int? DatevConsultantNumber { get; private set; }

    /// <summary>The number of the club at its tax adviser.</summary>
    public int? DatevClientNumber { get; private set; }

    /// <summary><paramref name="limits"/>: the whole list, <c>null</c> for the defaults of the country.</summary>
    public void SetTaxLimits(IReadOnlyCollection<TaxLimit>? limits)
    {
        if (limits is null)
        {
            TaxLimits = null;
            return;
        }

        var valid = limits.Select(l => l.Checked()).ToList();
        if (valid.Count > TaxLimit.MaxLimits || valid.Select(l => l.Key).Distinct().Count() != valid.Count)
            throw InvalidTaxLimit();
        TaxLimits = valid;
    }

    public void SetTaxLimitValue(string key, int year, int value)
    {
        // A leap year has 8784 hours
        if (value is < 0 or > 8784 || year is < 2000 or > 2100)
            throw InvalidTaxLimit();
        TaxLimitValues = [.. TaxLimitValues.Where(v => v.Key != key || v.Year != year), new TaxLimitValue(key, year, value)];
    }

    public int TaxLimitValue(string key, int year) => TaxLimitValues.FirstOrDefault(v => v.Key == key && v.Year == year)?.Value ?? 0;

    public void DismissCanteenHint() => CanteenHintDismissed = true;

    public void SetOptions(bool chargesVat, bool readsReceipts, int? datevConsultantNumber, int? datevClientNumber)
    {
        if (datevConsultantNumber is < 1001 or > 9_999_999 || datevClientNumber is < 1 or > 99_999)
            throw new PreconditionException(AccountingErrorCode.AccountingDatevNumbersInvalid, "Invalid DATEV numbers.");
        ChargesVat = chargesVat;
        ReadsReceipts = readsReceipts;
        DatevConsultantNumber = datevConsultantNumber;
        DatevClientNumber = datevClientNumber;
    }

    private static PreconditionException InvalidTaxLimit()
        => new(AccountingErrorCode.AccountingTaxLimitInvalid, [TaxLimit.MaxNameLength.ToString(System.Globalization.CultureInfo.InvariantCulture)], "Invalid tax limit.");
}

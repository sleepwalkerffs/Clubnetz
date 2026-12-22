using System.Globalization;
using Bookennis.Domain.Base;
using Bookennis.Domain.Exceptions;

namespace Bookennis.Domain.Accounting;

/// <summary>What the club plans to earn or spend in a fiscal year for a category (Voranschlag), optionally for one cost center.</summary>
public class BudgetLine : TenantDomainEntity, IAggregateRoot
{
    public const int MaxLines = 500;

    private BudgetLine() { }

    public BudgetLine(FiscalYear year, int categoryId, int? costCenterId, int amountCents)
    {
        year.EnsureOpen();
        if (amountCents is <= 0 or > AccountingEntry.MaxAmountCents)
            throw new PreconditionException(AccountingErrorCode.AccountingAmountInvalid, [(AccountingEntry.MaxAmountCents / 100).ToString(CultureInfo.InvariantCulture)], "Invalid amount.");

        ClubId = year.ClubId;
        FiscalYearId = year.Id;
        CategoryId = categoryId;
        CostCenterId = costCenterId;
        AmountCents = amountCents;
    }

    public int FiscalYearId { get; private set; }
    public int CategoryId { get; private set; }
    public int? CostCenterId { get; private set; }

    /// <summary>In the direction of the category: an income planned or an expense planned.</summary>
    public int AmountCents { get; private set; }
}

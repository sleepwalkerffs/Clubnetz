using System.Globalization;
using Bookennis.Domain.Exceptions;

namespace Bookennis.Domain.Accounting;

/// <summary>
/// VAT rates are basis points (2000 = 20 %), <c>null</c> = not subject to VAT or not stated. Every amount in the accounting is gross: the VAT is
/// a part of it.
/// </summary>
public static class Vat
{
    public const int MaxRateBp = 3000;

    public static int? CheckedRate(int? rateBp)
        => rateBp is < 0 or > MaxRateBp
            ? throw new PreconditionException(AccountingErrorCode.AccountingVatRateInvalid, [(MaxRateBp / 100).ToString(CultureInfo.InvariantCulture)], "Invalid VAT rate.")
            : rateBp;

    /// <summary>The VAT in a gross amount, rounded to the cent (half away from zero, the same for a refund).</summary>
    public static long Included(long grossCents, int? rateBp)
        => rateBp is not > 0 ? 0 : (long)Math.Round((decimal)grossCents * rateBp.Value / (10_000 + rateBp.Value), MidpointRounding.AwayFromZero);
}

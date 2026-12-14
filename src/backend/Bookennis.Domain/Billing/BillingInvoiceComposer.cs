namespace Bookennis.Domain.Billing;

/// <summary>The lines of the invoices of a subscription. Pure arithmetic: the handlers load the counts and save the result.</summary>
public static class BillingInvoiceComposer
{
    /// <summary>
    /// More members than were paid for in the year before, charged with the next year: for the <paramref name="Months"/> of that year that
    /// were billed, less the first-year discount of that year (<paramref name="DiscountPercent"/>).
    /// </summary>
    public record MemberTopUp(int Year, BillingPriceList PriceList, int Courts, int PaidMembers, int PeakMembers, IReadOnlyList<ClubModule> Modules,
        int Months = 12, int DiscountPercent = 0);

    /// <summary>
    /// The invoice of a year: the license, the courts tier by tier, courts × modules, members, the share of the year when it starts later
    /// than January (<paramref name="months"/> &lt; 12), the members of the year before that were not paid for, then the discounts and the credit.
    /// </summary>
    public static List<BillingInvoiceLine> Year(ClubSubscription subscription, BillingPriceList priceList, int year, int months, int courts, int members, MemberTopUp? topUp)
    {
        var price = BillingCalculator.YearPrice(priceList, courts, members, subscription.Modules);
        var lines = new List<BillingInvoiceLine> { new(BillingLineKind.License, 1, price.LicenseCents, price.LicenseCents) };
        lines.AddRange(price.CourtTiers.Select(t => new BillingInvoiceLine(BillingLineKind.Courts, t.Courts, t.PerCourtCents, t.AmountCents, FromCourt: t.FromCourt)));
        if (price.Selection.Modules.Count > 0)
        {
            lines.Add(new(BillingLineKind.Modules, courts, price.Selection.PerCourtCents, price.ModulesCents,
                [.. price.Selection.Modules], price.Selection.Packages.Select(p => p.Key).ToList()));
        }

        lines.Add(new(BillingLineKind.Members, members, priceList.PerMemberCents, price.MembersCents));

        if (months < 12)
        {
            var share = BillingCalculator.ShareOfYear(price.ListPriceCents, months);
            lines.Add(new(BillingLineKind.PartOfYear, 1, share - price.ListPriceCents, share - price.ListPriceCents, Months: months));
        }

        if (topUp is not null && topUp.PeakMembers > topUp.PaidMembers)
        {
            var before = BillingCalculator.YearPrice(topUp.PriceList, topUp.Courts, topUp.PaidMembers, topUp.Modules).ListPriceCents;
            var after = BillingCalculator.YearPrice(topUp.PriceList, topUp.Courts, topUp.PeakMembers, topUp.Modules).ListPriceCents;
            var amount = BillingCalculator.ShareOfYear(Math.Max(0, after - before), Math.Clamp(topUp.Months, 0, 12));
            amount -= BillingCalculator.PercentOf(amount, Math.Clamp(topUp.DiscountPercent, 0, 100));
            if (amount > 0)
            {
                lines.Add(new(BillingLineKind.AddedMembers, topUp.PeakMembers - topUp.PaidMembers, topUp.PriceList.PerMemberCents, amount,
                    Months: topUp.Months < 12 ? topUp.Months : null, Percent: topUp.DiscountPercent > 0 ? topUp.DiscountPercent : null, Year: topUp.Year));
            }
        }

        return Finish(subscription, priceList, year, lines);
    }

    /// <summary>Modules booked during a year for the rest of it: the difference of the year prices, for <paramref name="months"/> months.</summary>
    public static List<BillingInvoiceLine> AddedModules(ClubSubscription subscription, BillingPriceList priceList, int year, int months, IReadOnlyList<ClubModule> added)
    {
        var before = BillingCalculator.YearPrice(priceList, subscription.PaidCourts, subscription.PaidMembers, subscription.Modules);
        var after = BillingCalculator.YearPrice(priceList, subscription.PaidCourts, subscription.PaidMembers, subscription.Modules.Concat(added));
        var amount = BillingCalculator.ShareOfYear(Math.Max(0, after.ListPriceCents - before.ListPriceCents), months);
        var lines = new List<BillingInvoiceLine>
        {
            new(BillingLineKind.AddedModules, subscription.PaidCourts, after.Selection.PerCourtCents - before.Selection.PerCourtCents, amount,
                ClubModules.Normalize(added), after.Selection.Packages.Select(p => p.Key).ToList(), Months: months),
        };
        return Finish(subscription, priceList, year, lines);
    }

    /// <summary>Courts booked during a year for the rest of it.</summary>
    public static List<BillingInvoiceLine> AddedCourts(ClubSubscription subscription, BillingPriceList priceList, int year, int months, int added)
    {
        var before = BillingCalculator.YearPrice(priceList, subscription.PaidCourts, subscription.PaidMembers, subscription.Modules);
        var after = BillingCalculator.YearPrice(priceList, subscription.PaidCourts + added, subscription.PaidMembers, subscription.Modules);
        var yearCents = Math.Max(0, after.ListPriceCents - before.ListPriceCents);
        var amount = BillingCalculator.ShareOfYear(yearCents, months);
        var lines = new List<BillingInvoiceLine>
        {
            // The packages too, so the line reads "Basis + Complete" instead of every module
            new(BillingLineKind.AddedCourts, added, yearCents, amount, [.. after.Selection.Modules],
                after.Selection.Packages.Select(p => p.Key).ToList(), Months: months),
        };
        return Finish(subscription, priceList, year, lines);
    }

    /// <summary>The first year discount (only in the year the subscription starts), the club's discount, then the credit.</summary>
    private static List<BillingInvoiceLine> Finish(ClubSubscription subscription, BillingPriceList priceList, int year, List<BillingInvoiceLine> lines)
    {
        var total = lines.Sum(l => l.AmountCents);

        var firstYear = year == subscription.StartYear ? subscription.FirstYearDiscountWith(priceList) : 0;
        if (firstYear > 0 && total > 0)
        {
            var discount = BillingCalculator.PercentOf(total, firstYear);
            lines.Add(new(BillingLineKind.FirstYearDiscount, 1, -discount, -discount, Percent: firstYear));
            total -= discount;
        }

        if (subscription.DiscountPercent > 0 && total > 0)
        {
            var discount = BillingCalculator.PercentOf(total, subscription.DiscountPercent);
            lines.Add(new(BillingLineKind.ClubDiscount, 1, -discount, -discount, Percent: subscription.DiscountPercent));
            total -= discount;
        }

        if (subscription.CreditCents > 0 && total > 0)
        {
            var credit = subscription.UseCredit(total);
            lines.Add(new(BillingLineKind.Credit, 1, -credit, -credit));
        }

        return lines;
    }
}

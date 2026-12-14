using Bookennis.Domain.Billing;
using Dto = Bookennis.Shared.Controller.Billing;

namespace Bookennis.Api.Business.Billing;

public static class BillingMapper
{
    public static Dto.ModuleGrantDto ToDto(ClubModuleGrant grant, DateOnly today) => new()
    {
        Id = grant.Id,
        Module = (Dto.ClubModule)grant.Module,
        Source = (Dto.ModuleGrantSource)grant.Source,
        ValidFrom = grant.ValidFrom,
        ValidUntil = grant.ValidUntil,
        Note = grant.Note,
        IsActive = grant.IsActiveOn(today),
        IsFree = grant.IsFree,
        IsRevoked = grant.IsRevoked,
        // Revoked the day it was changed last (an ended grant is changed by nothing else); a grant made revoked has no change
        RevokedOn = grant.IsRevoked ? DateOnly.FromDateTime(grant.Metadata.Modified ?? grant.Metadata.Created) : null,
    };

    public static Dto.PriceListDto ToDto(BillingPriceList priceList, DateOnly today, bool isInUse, bool isCurrent = false) => new()
    {
        Id = priceList.Id,
        ValidFrom = priceList.ValidFrom,
        Currency = priceList.Currency,
        LicenseCents = priceList.LicenseCents,
        CourtTiers = priceList.CourtTiers.Select(t => new Dto.CourtTierDto { FromCourt = t.FromCourt, PerCourtCents = t.PerCourtCents }).ToList(),
        PerMemberCents = priceList.PerMemberCents,
        FirstYearDiscountPercent = priceList.FirstYearDiscountPercent,
        PriceGuaranteeYears = priceList.PriceGuaranteeYears,
        ModulePrices = priceList.ModulePrices.Select(p => new Dto.ModulePriceDto { Module = (Dto.ClubModule)p.Module, PerCourtCents = p.PerCourtCents }).ToList(),
        Packages = priceList.Packages.Select(p => new Dto.BillingPackageDto
        {
            Key = p.Key,
            NameEn = p.NameEn,
            NameDe = p.NameDe,
            Modules = p.Modules.Select(m => (Dto.ClubModule)m).ToList(),
            PerCourtCents = p.PerCourtCents,
            SortOrder = p.SortOrder,
        }).ToList(),
        IsCurrent = isCurrent,
        IsInUse = isInUse,
    };

    public static BillingPriceList.PriceData ToData(Dto.SavePriceListModel model) => new(
        model.LicenseCents,
        (model.CourtTiers ?? []).OfType<Dto.CourtTierDto>().Select(t => new CourtTier(t.FromCourt, t.PerCourtCents)).ToList(),
        model.PerMemberCents,
        model.FirstYearDiscountPercent,
        model.PriceGuaranteeYears,
        model.ModulePrices.Select(p => new ModulePrice((ClubModule)p.Module, p.PerCourtCents)).ToList(),
        model.Packages.Select(p => new BillingPackage(p.Key ?? "", p.NameEn ?? "", p.NameDe ?? "", p.Modules.Select(m => (ClubModule)m).ToList(), p.PerCourtCents, p.SortOrder)).ToList());

    public static Dto.PriceQuoteResult ToQuote(BillingPriceList priceList, BillingYearPrice price) => new()
    {
        Currency = priceList.Currency,
        Courts = price.Courts,
        Members = price.Members,
        LicenseCents = price.LicenseCents,
        CourtTiers = price.CourtTiers.Select(t => new Dto.CourtTierShareDto
        {
            FromCourt = t.FromCourt,
            ToCourt = t.ToCourt,
            Courts = t.Courts,
            PerCourtCents = t.PerCourtCents,
            AmountCents = t.AmountCents,
        }).ToList(),
        CourtsCents = price.CourtsCents,
        ModulesPerCourtCents = price.Selection.PerCourtCents,
        ModulesCents = price.ModulesCents,
        MembersCents = price.MembersCents,
        YearCents = price.ListPriceCents,
        FirstYearCents = price.ListPriceCents - BillingCalculator.PercentOf(price.ListPriceCents, priceList.FirstYearDiscountPercent),
        FirstYearDiscountPercent = priceList.FirstYearDiscountPercent,
        PackageKeys = price.Selection.Packages.Select(p => p.Key).ToList(),
        SingleModules = price.Selection.SingleModules.Select(m => (Dto.ClubModule)m).ToList(),
        Modules = price.Selection.Modules.Select(m => (Dto.ClubModule)m).ToList(),
    };

    public static Dto.SubscriptionDto ToDto(ClubSubscription subscription, DateOnly today) => new()
    {
        Status = (Dto.SubscriptionStatus)subscription.Status,
        StartYear = subscription.StartYear,
        PaidYear = subscription.PaidYear,
        PaidCourts = subscription.PaidCourts,
        PaidMembers = subscription.PaidMembers,
        Modules = subscription.Modules.Select(m => (Dto.ClubModule)m).ToList(),
        DiscountPercent = subscription.DiscountPercent,
        FirstYearDiscountPercent = subscription.FirstYearDiscountPercent,
        CreditCents = subscription.CreditCents,
        GuaranteedUntilYear = subscription.GuaranteedUntilYear,
        PriceListId = subscription.PriceListId,
        Contact = ToDto(subscription.Contact),
        PaidUntil = subscription.PaidUntil,
        HasCourtLimit = subscription.CoversYear(today.Year),
    };

    public static Dto.BillingContactDto ToDto(BillingContact contact) => new()
    {
        Name = contact.Name,
        Email = contact.Email,
        Street = contact.Street,
        ZipCode = contact.ZipCode,
        City = contact.City,
        CountryCode = contact.CountryCode,
        VatId = contact.VatId,
    };

    public static BillingContact ToContact(Dto.BillingContactDto? dto)
        => BillingContact.Create(dto?.Name, dto?.Email, dto?.Street, dto?.ZipCode, dto?.City, dto?.CountryCode, dto?.VatId);

    public static Dto.BillingInvoiceDto ToDto(ClubBillingInvoice invoice, DateOnly today) => new()
    {
        Id = invoice.Id,
        Year = invoice.Year,
        Kind = (Dto.BillingInvoiceKind)invoice.Kind,
        Status = (Dto.BillingInvoiceStatus)invoice.Status,
        TotalCents = invoice.TotalCents,
        Currency = invoice.Currency,
        IssuedOn = invoice.IssuedOn,
        DueOn = invoice.DueOn,
        PaidAt = invoice.PaidAt,
        Number = invoice.Number,
        HostedUrl = invoice.HostedUrl,
        PdfUrl = invoice.PdfUrl,
        IsOverdue = invoice.IsOverdue(today),
        PaidOutsideStripe = invoice.PaidOutsideStripe,
        PaymentProcessing = invoice.PaymentProcessing,
        ModulesPaused = invoice.HasPausedModules,
        ModulesPausedOn = invoice.ModulesPausedOn,
        Lines = invoice.Lines.Select(ToDto).ToList(),
    };

    public static Dto.BillingInvoiceLineDto ToDto(BillingInvoiceLine line) => new()
    {
        Kind = (Dto.BillingLineKind)line.Kind,
        Quantity = line.Quantity,
        UnitCents = line.UnitCents,
        AmountCents = line.AmountCents,
        Modules = (line.Modules ?? []).Select(m => (Dto.ClubModule)m).ToList(),
        PackageKeys = line.PackageKeys ?? [],
        Percent = line.Percent,
        Months = line.Months,
        Year = line.Year,
        FromCourt = line.FromCourt,
    };

    /// <summary>What the platform administrator grants: modules and the basis, each once, the basis first.</summary>
    public static List<ClubModule> ToGrantModules(IEnumerable<Dto.ClubModule>? modules)
    {
        var list = (modules ?? []).Select(m => (ClubModule)m).ToList();
        if (list.Any(m => !ClubModules.IsGrantable(m)))
            throw new Domain.Exceptions.PreconditionException(BillingErrorCode.BillingUnknownModule, "Unknown module.");
        return ClubModules.Grantable.Where(list.Contains).ToList();
    }

    public static List<ClubModule> ToModules(IEnumerable<Dto.ClubModule>? modules)
    {
        var list = (modules ?? []).Select(m => (ClubModule)m).ToList();
        if (list.Any(m => !ClubModules.IsKnown(m)))
            throw new Domain.Exceptions.PreconditionException(BillingErrorCode.BillingUnknownModule, "Unknown module.");
        return ClubModules.Normalize(list);
    }
}

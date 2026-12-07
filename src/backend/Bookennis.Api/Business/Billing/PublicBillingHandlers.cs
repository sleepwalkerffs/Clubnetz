using Bookennis.Api.Data;
using Bookennis.Domain.Billing;
using Bookennis.Domain.Clubs;
using Microsoft.EntityFrameworkCore;
using Dto = Bookennis.Shared.Controller.Billing;

namespace Bookennis.Api.Business.Billing;

/// <summary>The prices valid today, for the public price page. Contains nothing about clubs.</summary>
public record GetBillingCatalog : IQuery<Dto.BillingCatalogDto>
{
    public class Handler(AppDbContext context) : IRequestHandler<GetBillingCatalog, Dto.BillingCatalogDto>
    {
        public async Task<Dto.BillingCatalogDto> Handle(GetBillingCatalog request, CancellationToken cancellationToken)
        {
            var today = ClubTimeZone.Today(ClubTimeZone.Default);
            var priceList = await context.BillingPriceLists.Where(p => p.ValidFrom <= today).OrderByDescending(p => p.ValidFrom).FirstOrDefaultAsync(cancellationToken);
            return new Dto.BillingCatalogDto { PriceList = priceList is null ? null : BillingMapper.ToDto(priceList, today, isInUse: false, isCurrent: true) };
        }
    }
}

/// <summary>The price calculator: what a year costs at list price for some courts, members and modules.</summary>
public record GetPriceQuote(Dto.PriceQuoteRequest Request) : IQuery<Dto.PriceQuoteResult>
{
    public class Handler(AppDbContext context) : IRequestHandler<GetPriceQuote, Dto.PriceQuoteResult>
    {
        public async Task<Dto.PriceQuoteResult> Handle(GetPriceQuote request, CancellationToken cancellationToken)
        {
            var priceList = await context.GetPriceListValidOn(ClubTimeZone.Today(ClubTimeZone.Default), cancellationToken);
            var price = BillingCalculator.YearPrice(priceList, request.Request.Courts, request.Request.Members, BillingMapper.ToModules(request.Request.Modules));
            return BillingMapper.ToQuote(priceList, price);
        }
    }
}

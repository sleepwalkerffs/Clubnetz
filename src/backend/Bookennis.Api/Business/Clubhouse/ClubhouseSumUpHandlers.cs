using System.Security.Cryptography;
using Bookennis.Api.Business.Clubhouse.SumUp;
using Bookennis.Api.Config;
using Bookennis.Api.Data;
using Bookennis.Api.Infrastructure.Exceptions;
using Bookennis.Domain.Clubhouse;
using Bookennis.Domain.Exceptions;
using Bookennis.Api.Business.Permissions;
using Bookennis.Domain.Members;
using Bookennis.Domain.Permissions;
using Bookennis.Shared.Controller.Clubhouse;
using Fusonic.Extensions.Common.Entities;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using ClubhouseTabPaymentStatus = Bookennis.Domain.Clubhouse.ClubhouseTabPaymentStatus;

namespace Bookennis.Api.Business.Clubhouse;

/// <summary>
/// The <c>state</c> of the OAuth flow: which club the host connects and who started it, encrypted and valid for a short time. The
/// callback only accepts it from the browser of the same user, so nobody can slip their own SumUp account into a host's clubhouse.
/// </summary>
public class SumUpOAuthState(IDataProtectionProvider provider)
{
    public static readonly TimeSpan Lifetime = TimeSpan.FromMinutes(30);

    private readonly ITimeLimitedDataProtector protector = provider.CreateProtector("Bookennis.Clubhouse.SumUp.OAuthState.v1").ToTimeLimitedDataProtector();

    public string Create(int clubId, int userId)
        => protector.Protect($"{clubId}:{userId}:{Convert.ToHexString(RandomNumberGenerator.GetBytes(16))}", Lifetime);

    public bool TryRead(string? state, out int clubId, out int userId)
    {
        clubId = 0;
        userId = 0;
        if (string.IsNullOrWhiteSpace(state))
            return false;

        string text;
        try
        {
            text = protector.Unprotect(state, out _);
        }
        catch (CryptographicException)
        {
            return false;
        }

        var parts = text.Split(':');
        return parts.Length == 3 && int.TryParse(parts[0], out clubId) && int.TryParse(parts[1], out userId);
    }
}

public static class ClubhouseSumUpRules
{
    /// <summary>
    /// Where the host's money goes is decided by a member of the club with the permission <see cref="Permission.ClubhouseHost"/> (the
    /// host and admins by default, or whoever the club gave it) - not in support mode, where there is no member. The callback of SumUp has
    /// no club in its route, so the handlers check it themselves.
    /// </summary>
    public static async Task<int> GetRequiredHostMemberId(this AppDbContext context, int clubId, int userId, CancellationToken cancellationToken)
    {
        var members = await context.ClubMembers.IgnoreQueryFilters()
            .Where(m => m.ClubId == clubId && m.UserId == userId)
            .OrderBy(m => m.Id)
            .Select(m => new { m.Id, m.UserRoles })
            .ToListAsync(cancellationToken);

        foreach (var member in members)
        {
            if (await PermissionEvaluator.Has(context, clubId, member.Id, member.UserRoles, Permission.ClubhouseHost, null, null, cancellationToken))
                return member.Id;
        }

        throw new AccessDeniedException("Only a member with the permission of the clubhouse host connects the SumUp account.");
    }
}

/// <summary>The SumUp account of the clubhouse host: status only, never a token.</summary>
public record GetClubhouseSumUpAccount(int ClubId) : IQuery<ClubhouseSumUpAccountDto>
{
    public class Handler(AppDbContext context, ISumUpGateway gateway) : IRequestHandler<GetClubhouseSumUpAccount, ClubhouseSumUpAccountDto>
    {
        public async Task<ClubhouseSumUpAccountDto> Handle(GetClubhouseSumUpAccount request, CancellationToken cancellationToken)
        {
            var account = await context.ClubhouseSumUpAccounts.AsNoTracking()
                .Where(a => a.ClubId == request.ClubId)
                .Select(a => new { a.MerchantCode, a.MerchantName, a.ConnectedAt, a.NeedsReconnect })
                .FirstOrDefaultAsync(cancellationToken);

            var pending = await context.ClubhouseTabPayments
                .CountAsync(p => p.ClubId == request.ClubId && p.Status == ClubhouseTabPaymentStatus.Pending, cancellationToken);

            return new ClubhouseSumUpAccountDto
            {
                IsConfigured = gateway.IsConfigured,
                IsConnected = account is not null,
                NeedsReconnect = account?.NeedsReconnect ?? false,
                MerchantCode = account?.MerchantCode,
                MerchantName = account?.MerchantName,
                ConnectedAt = account?.ConnectedAt,
                PendingPayments = pending,
            };
        }
    }
}

/// <summary>The page of SumUp where the host signs in and allows Clubnetz to take payments to the host's account.</summary>
public record StartClubhouseSumUpConnect(int ClubId, int UserId) : IQuery<ClubhouseRedirectResult>
{
    public class Handler(AppDbContext context, ISumUpGateway gateway, SumUpOAuthState state, AppSettings appSettings)
        : IRequestHandler<StartClubhouseSumUpConnect, ClubhouseRedirectResult>
    {
        public async Task<ClubhouseRedirectResult> Handle(StartClubhouseSumUpConnect request, CancellationToken cancellationToken)
        {
            if (!gateway.IsConfigured)
                throw new PreconditionException(ClubhouseErrorCode.ClubhouseOnlinePaymentNotAvailable, "SumUp is not configured.");

            await context.GetRequiredHostMemberId(request.ClubId, request.UserId, cancellationToken);
            return new ClubhouseRedirectResult { Url = gateway.AuthorizeUrl(state.Create(request.ClubId, request.UserId), appSettings.SumUpRedirectUri()) };
        }
    }
}

/// <summary>
/// The host comes back from SumUp (the OAuth callback): exchanges the code for the tokens, reads the merchant account and stores both.
/// Returns the page of the app to send the browser to; it never fails with an error page, because the browser arrives from SumUp.
/// </summary>
public record CompleteClubhouseSumUpConnect(int UserId, string? Code, string? State, string? Error) : ICommand<string>
{
    public class Handler(
        AppDbContext context,
        ISumUpGateway gateway,
        SumUpOAuthState oauthState,
        SumUpTokenProtector protector,
        AppSettings appSettings,
        ILogger<CompleteClubhouseSumUpConnect> logger) : IRequestHandler<CompleteClubhouseSumUpConnect, string>
    {
        public async Task<string> Handle(CompleteClubhouseSumUpConnect request, CancellationToken cancellationToken)
        {
            if (!oauthState.TryRead(request.State, out var clubId, out var userId))
                return "/";

            // The state was started by somebody else (a link sent to the host): nothing is connected
            if (userId != request.UserId)
                return "/accessdenied";

            int memberId;
            try
            {
                memberId = await context.GetRequiredHostMemberId(clubId, request.UserId, cancellationToken);
            }
            catch (AccessDeniedException)
            {
                return "/accessdenied";
            }

            var page = $"/clubs/{clubId}/clubhouse?view=sumup";
            if (!string.IsNullOrEmpty(request.Error) || string.IsNullOrEmpty(request.Code) || !gateway.IsConfigured)
                return $"{page}&sumup=failed";

            SumUpTokens tokens;
            SumUpMerchant merchant;
            try
            {
                tokens = await gateway.ExchangeCode(request.Code, appSettings.SumUpRedirectUri(), cancellationToken);
                if (tokens.RefreshToken is null)
                    throw new SumUpException("SumUp returned no refresh token.");

                merchant = await gateway.GetMerchant(tokens.AccessToken, cancellationToken);
            }
            catch (SumUpException e)
            {
                logger.LogWarning(e, "Connecting the SumUp account of club {ClubId} failed.", clubId);
                return $"{page}&sumup=failed";
            }

            var encrypted = protector.Protect(tokens);
            var now = DateTimeOffset.UtcNow;
            await context.LockClubhouseSumUpAccount(clubId, cancellationToken);
            var account = await context.ClubhouseSumUpAccounts.IgnoreQueryFilters().FirstOrDefaultAsync(a => a.ClubId == clubId, cancellationToken);

            // Connecting again keeps the merchant account the host chose, as long as the user may still act for it
            if (account is not null && account.MerchantCode != merchant.MerchantCode)
                merchant = await FindMerchant(tokens.AccessToken, account.MerchantCode, clubId, cancellationToken) ?? merchant;
            if (account is null)
                context.ClubhouseSumUpAccounts.Add(new ClubhouseSumUpAccount(clubId, merchant.MerchantCode, merchant.Name, memberId, encrypted, now));
            else
                account.Reconnect(merchant.MerchantCode, merchant.Name, memberId, encrypted, now);

            await context.SaveChangesAsync(cancellationToken);
            return $"{page}&sumup=connected";
        }

        private async Task<SumUpMerchant?> FindMerchant(string accessToken, string merchantCode, int clubId, CancellationToken cancellationToken)
        {
            try
            {
                return (await gateway.GetMerchants(accessToken, cancellationToken)).FirstOrDefault(m => m.MerchantCode == merchantCode);
            }
            catch (SumUpException e)
            {
                logger.LogWarning(e, "The merchant accounts of the SumUp user of club {ClubId} could not be listed.", clubId);
                return null;
            }
        }
    }
}

/// <summary>
/// The merchant accounts the connected SumUp user may act for, e.g. a business and its sandbox: the host chooses which one gets the
/// money. Asks SumUp, so only when the host opens the choice.
/// </summary>
public record GetClubhouseSumUpMerchants(int ClubId, int UserId) : IQuery<List<ClubhouseSumUpMerchantDto>>
{
    public class Handler(AppDbContext context, ISumUpGateway gateway, ISumUpAccessTokens tokens)
        : IRequestHandler<GetClubhouseSumUpMerchants, List<ClubhouseSumUpMerchantDto>>
    {
        public async Task<List<ClubhouseSumUpMerchantDto>> Handle(GetClubhouseSumUpMerchants request, CancellationToken cancellationToken)
        {
            await context.GetRequiredHostMemberId(request.ClubId, request.UserId, cancellationToken);
            var account = await context.ClubhouseSumUpAccounts.FirstOrDefaultAsync(a => a.ClubId == request.ClubId, cancellationToken)
                          ?? throw new PreconditionException(ClubhouseErrorCode.ClubhouseOnlinePaymentNotAvailable, "No SumUp account is connected.");

            var merchants = await gateway.ListMerchants(tokens, account, cancellationToken);

            // The chosen account may be missing from the list (SumUp does not list it any more): show it anyway, it is still in use
            if (merchants.All(m => m.MerchantCode != account.MerchantCode))
                merchants.Insert(0, new SumUpMerchant(account.MerchantCode, account.MerchantName));

            return merchants
                .Select(m => new ClubhouseSumUpMerchantDto
                {
                    MerchantCode = m.MerchantCode,
                    Name = m.Name,
                    IsSandbox = m.IsSandbox,
                    IsSelected = m.MerchantCode == account.MerchantCode,
                })
                .ToList();
        }
    }
}

/// <summary>
/// The host chooses the merchant account that gets the money: one the connected SumUp user may act for (SumUp is asked). Not while a
/// member is paying, because that payment belongs to the account chosen before.
/// </summary>
public record ChooseClubhouseSumUpMerchant(int ClubId, int UserId, string MerchantCode) : ICommand<ClubhouseSumUpAccountDto>
{
    public class Handler(AppDbContext context, ISumUpGateway gateway, ISumUpAccessTokens tokens, IMediator mediator)
        : IRequestHandler<ChooseClubhouseSumUpMerchant, ClubhouseSumUpAccountDto>
    {
        public async Task<ClubhouseSumUpAccountDto> Handle(ChooseClubhouseSumUpMerchant request, CancellationToken cancellationToken)
        {
            await context.GetRequiredHostMemberId(request.ClubId, request.UserId, cancellationToken);
            await context.LockClubhouseSumUpAccount(request.ClubId, cancellationToken);
            var account = await context.ClubhouseSumUpAccounts.FirstOrDefaultAsync(a => a.ClubId == request.ClubId, cancellationToken)
                          ?? throw new PreconditionException(ClubhouseErrorCode.ClubhouseOnlinePaymentNotAvailable, "No SumUp account is connected.");

            if (account.MerchantCode != request.MerchantCode)
            {
                if (await context.ClubhouseTabPayments.AnyAsync(p => p.ClubId == request.ClubId && p.Status == ClubhouseTabPaymentStatus.Pending, cancellationToken))
                    throw new PreconditionException(ClubhouseErrorCode.ClubhouseSumUpPaymentsRunning, "A member is paying a tab right now.");

                var merchant = (await gateway.ListMerchants(tokens, account, cancellationToken)).FirstOrDefault(m => m.MerchantCode == request.MerchantCode)
                               ?? throw new EntityNotFoundException(typeof(ClubhouseSumUpAccount));

                account.ChooseMerchant(merchant.MerchantCode, merchant.Name);
                await context.SaveChangesAsync(cancellationToken);
            }

            return await mediator.Send(new GetClubhouseSumUpAccount(request.ClubId), cancellationToken);
        }
    }
}

internal static class ClubhouseSumUpMerchants
{
    /// <summary>The merchant accounts of the connected user; a refused token or an unreachable SumUp becomes an error code.</summary>
    public static async Task<List<SumUpMerchant>> ListMerchants(this ISumUpGateway gateway, ISumUpAccessTokens tokens, ClubhouseSumUpAccount account,
        CancellationToken cancellationToken)
    {
        try
        {
            return await gateway.GetMerchants(await tokens.Get(account, cancellationToken), cancellationToken);
        }
        catch (SumUpAuthorizationException)
        {
            throw new PreconditionException(ClubhouseErrorCode.ClubhouseOnlinePaymentNotAvailable, "The SumUp account has to be connected again.");
        }
        catch (SumUpException e)
        {
            throw new PreconditionException(ClubhouseErrorCode.ClubhouseSumUpUnavailable, [e.Message], "SumUp declined the request or could not be reached.");
        }
    }
}

/// <summary>
/// Disconnects the host's SumUp account: members can't pay in the app any more. Not while a member is paying, because that payment
/// could not be checked any more. The access stays allowed at SumUp until the host removes it there.
/// </summary>
public record DisconnectClubhouseSumUp(int ClubId, int UserId) : ICommand
{
    public class Handler(AppDbContext context) : IRequestHandler<DisconnectClubhouseSumUp>
    {
        public async Task<Unit> Handle(DisconnectClubhouseSumUp request, CancellationToken cancellationToken)
        {
            await context.GetRequiredHostMemberId(request.ClubId, request.UserId, cancellationToken);
            await context.LockClubhouseSumUpAccount(request.ClubId, cancellationToken);

            var account = await context.ClubhouseSumUpAccounts.FirstOrDefaultAsync(a => a.ClubId == request.ClubId, cancellationToken);
            if (account is null)
                return default;

            if (await context.ClubhouseTabPayments.AnyAsync(p => p.ClubId == request.ClubId && p.Status == ClubhouseTabPaymentStatus.Pending, cancellationToken))
                throw new PreconditionException(ClubhouseErrorCode.ClubhouseSumUpPaymentsRunning, "A member is paying a tab right now.");

            context.ClubhouseSumUpAccounts.Remove(account);
            await context.SaveChangesAsync(cancellationToken);
            return default;
        }
    }
}

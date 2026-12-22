using System.Net;
using System.Threading.RateLimiting;
using Bookennis.Api.Infrastructure.Identity;
using Bookennis.Api.Infrastructure.User;
using Bookennis.Shared.Controller.Shared;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.AspNetCore.RateLimiting;

namespace Bookennis.Api.Infrastructure.Configuration;

/// <summary>
/// Limits the anonymous account endpoints (login, registration, password reset, ...) per client IP to slow down brute force and
/// email flooding. Use <see cref="EnableRateLimitingAttribute"/> with one of the policy names on the controller actions.
/// </summary>
public static class RateLimitingConfiguration
{
    /// <summary>Endpoints that check credentials or tokens (login, guest login, reset password, confirm email).</summary>
    public const string AuthenticationPolicy = "Authentication";

    /// <summary>Endpoints that send an email to an address given in the request (register, forgot password, change email).</summary>
    public const string EmailPolicy = "Email";

    /// <summary>Messages of a signed-in user to the support of the platform: per user, so they never use up the email limit of an address.</summary>
    public const string SupportPolicy = "Support";

    /// <summary>Reading receipts with an AI model costs money: per user, enough for a year's receipts in an afternoon.</summary>
    public const string ReceiptReadingPolicy = "ReceiptReading";

    /// <summary>Members sending receipts: up to 50 MB per request, so one at a time and not many an hour.</summary>
    public const string ExpenseClaimPolicy = "ExpenseClaim";

    /// <summary>All receipts of a year in a ZIP: written to a temporary file each time.</summary>
    public const string ReceiptExportPolicy = "ReceiptExport";

    public const string TooManyRequestsErrorCode = "TooManyRequests";

    /// <summary>How many requests a single club API key may send per minute.</summary>
    public const int ClubApiKeyRequestsPerMinute = 120;

    public static void AddRateLimiting(this WebApplicationBuilder builder)
    {
        // Azure App Service terminates TLS in front of the app and appends the client IP to X-Forwarded-For. Only the last
        // (rightmost) entry is trusted, so a client can't bypass the limits with a forged header.
        builder.Services.Configure<ForwardedHeadersOptions>(options =>
        {
            options.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
            options.ForwardLimit = 1;
            options.KnownIPNetworks.Clear();
            options.KnownProxies.Clear();
        });

        builder.Services.AddRateLimiter(options =>
        {
            options.RejectionStatusCode = (int)HttpStatusCode.TooManyRequests;

            // Requests made with a club API key are limited per key on every endpoint, signed-in users are not limited here
            options.GlobalLimiter = PartitionedRateLimiter.Create<HttpContext, string>(context =>
                context.User.GetClubApiKeyId() is { } keyId
                    ? RateLimitPartition.GetFixedWindowLimiter(
                        $"club-api-key:{keyId}",
                        _ => new FixedWindowRateLimiterOptions { PermitLimit = ClubApiKeyRequestsPerMinute, Window = TimeSpan.FromMinutes(1), QueueLimit = 0 })
                    : RateLimitPartition.GetNoLimiter(""));

            options.AddPolicy(AuthenticationPolicy, context => PerClientIp(context, permitLimit: 10, window: TimeSpan.FromMinutes(1)));
            options.AddPolicy(EmailPolicy, context => PerClientIp(context, permitLimit: 5, window: TimeSpan.FromMinutes(15)));
            options.AddPolicy(SupportPolicy, context => RateLimitPartition.GetFixedWindowLimiter(
                context.User.TryGetId(out var userId) ? $"support-user:{userId}" : $"support-ip:{ClientPartition(context.Connection.RemoteIpAddress)}",
                _ => new FixedWindowRateLimiterOptions { PermitLimit = 5, Window = TimeSpan.FromHours(1), QueueLimit = 0 }));
            options.AddPolicy(ReceiptReadingPolicy, context => RateLimitPartition.GetFixedWindowLimiter(
                context.User.TryGetId(out var userId) ? $"receipts-user:{userId}" : $"receipts-ip:{ClientPartition(context.Connection.RemoteIpAddress)}",
                _ => new FixedWindowRateLimiterOptions { PermitLimit = 100, Window = TimeSpan.FromHours(1), QueueLimit = 0 }));

            options.AddPolicy(ExpenseClaimPolicy, context => RateLimitPartition.Get(
                context.User.TryGetId(out var userId) ? $"claims-user:{userId}" : $"claims-ip:{ClientPartition(context.Connection.RemoteIpAddress)}",
                _ => RateLimiter.CreateChained(
                    new FixedWindowRateLimiter(new FixedWindowRateLimiterOptions { PermitLimit = 30, Window = TimeSpan.FromHours(1), QueueLimit = 0 }),
                    new ConcurrencyLimiter(new ConcurrencyLimiterOptions { PermitLimit = 2, QueueLimit = 0 }))));
            options.AddPolicy(ReceiptExportPolicy, context => RateLimitPartition.GetFixedWindowLimiter(
                context.User.TryGetId(out var userId) ? $"receipt-export-user:{userId}" : $"receipt-export-ip:{ClientPartition(context.Connection.RemoteIpAddress)}",
                _ => new FixedWindowRateLimiterOptions { PermitLimit = 5, Window = TimeSpan.FromHours(1), QueueLimit = 0 }));

            options.OnRejected = async (context, cancellationToken) =>
            {
                if (context.Lease.TryGetMetadata(MetadataName.RetryAfter, out var retryAfter))
                    context.HttpContext.Response.Headers.RetryAfter = ((int)Math.Ceiling(retryAfter.TotalSeconds)).ToString();

                await context.HttpContext.Response.WriteAsJsonAsync(
                    new ErrorCodeResponse("Too many requests. Please try again later.", TooManyRequestsErrorCode, null),
                    cancellationToken);
            };
        });
    }

    private static RateLimitPartition<string> PerClientIp(HttpContext context, int permitLimit, TimeSpan window)
        => RateLimitPartition.GetFixedWindowLimiter(
            ClientPartition(context.Connection.RemoteIpAddress),
            _ => new FixedWindowRateLimiterOptions { PermitLimit = permitLimit, Window = window, QueueLimit = 0 });

    /// <summary>
    /// The partition of a client for the per-IP limits. An IPv6 client usually owns a whole /64 network and can pick a new address
    /// for every request, so IPv6 addresses are limited per /64; IPv4 (also mapped into IPv6) per address.
    /// </summary>
    public static string ClientPartition(IPAddress? address)
    {
        if (address is null)
            return "unknown";
        if (address.IsIPv4MappedToIPv6)
            address = address.MapToIPv4();
        if (address.AddressFamily != System.Net.Sockets.AddressFamily.InterNetworkV6)
            return address.ToString();

        var bytes = address.GetAddressBytes();
        Array.Clear(bytes, 8, 8);
        return new IPAddress(bytes) + "/64";
    }
}

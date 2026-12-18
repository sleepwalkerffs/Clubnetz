using System.Net;
using Bookennis.Api.Data;
using Bookennis.Api.Infrastructure.Identity;
using Bookennis.Domain.User;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Identity;

namespace Bookennis.Api.Infrastructure.Configuration;

public static class IdentityAndAuthenticationConfiguration
{
    public static void AddIdentityAndAuthentication(this WebApplicationBuilder builder)
    {
        var services = builder.Services;

        services.AddIdentity<Domain.User.User, UserRole>(options =>
                 {
                     //most of the standard stuff is set to true so we leave it at that:
                     //Uppercase, lowercase, special char, digit and so on
                     options.Password.RequiredLength = 8;
                     options.User.RequireUniqueEmail = true;
                     options.SignIn.RequireConfirmedEmail = true;

                     // Brute force protection: after 5 wrong passwords (login or re-authentication) the account is locked for 15 minutes
                     options.Lockout.AllowedForNewUsers = true;
                     options.Lockout.MaxFailedAccessAttempts = 5;
                     options.Lockout.DefaultLockoutTimeSpan = TimeSpan.FromMinutes(15);
                 })
                .AddEntityFrameworkStores<AppDbContext>()
                .AddClaimsPrincipalFactory<CustomUserClaimsPrincipalFactory>()
                .AddDefaultTokenProviders()
                .AddTokenProvider<InvitationTokenProvider>(InvitationTokenProvider.ProviderName);

        // The security stamp check rebuilds the principal every 30 minutes: an impersonated session has to stay one (audit log, banner)
        services.Configure<SecurityStampValidatorOptions>(options => options.OnRefreshingPrincipal = context =>
        {
            var claims = context.CurrentPrincipal?.Claims
                                .Where(c => c.Type is Audit.ImpersonationClaims.ImpersonatorId or Audit.ImpersonationClaims.ImpersonatorName)
                                .ToList() ?? [];
            if (claims.Count != 0 && context.NewPrincipal?.Identity is System.Security.Claims.ClaimsIdentity identity)
                identity.AddClaims(claims.Select(c => new System.Security.Claims.Claim(c.Type, c.Value)));
            return Task.CompletedTask;
        });

        // Whether a user is blocked, for a few seconds (BlockedUsers)
        services.AddMemoryCache();

        var demo = builder.Configuration.GetValue<bool>("Demo:Enabled");

        // Club API keys: not a default scheme, it is only used by the policies that list it
        services.AddAuthentication()
                .AddScheme<AuthenticationSchemeOptions, ClubApiKeyAuthenticationHandler>(CustomAuthenticationSchemes.ClubApiKey, configureOptions: null);

        services.ConfigureApplicationCookie(options =>
        {
            options.Cookie.Name = CustomAuthenticationSchemes.Cookie;
            options.Cookie.HttpOnly = true;
            options.Cookie.IsEssential = true;
            options.ExpireTimeSpan = TimeSpan.FromDays(5);
            options.ReturnUrlParameter = CookieAuthenticationDefaults.ReturnUrlParameter;
            options.SlidingExpiration = true;

            options.Events = new CookieAuthenticationEvents
            {
                OnRedirectToLogin = context =>
                {
                    if (context.Request.Path.StartsWithSegments("/api"))
                        context.Response.StatusCode = (int)HttpStatusCode.Unauthorized;

                    return Task.CompletedTask;
                },
                OnRedirectToAccessDenied = context =>
                {
                    if (context.Request.Path.StartsWithSegments("/api"))
                        context.Response.StatusCode = (int)HttpStatusCode.Forbidden;

                    return Task.CompletedTask;
                },

                // Replacing the events dropped the check Identity installs: without it a changed password, email or a deleted account
                // never ended the other sessions. It compares the security stamp every ValidationInterval (30 minutes by default).
                // A blocked user is signed out first, on the next request (BlockedUsers).
                OnValidatePrincipal = async context =>
                {
                    await BlockedUsers.RejectWhenBlocked(context);
                    if (context.Principal is not null)
                        await SecurityStampValidator.ValidatePrincipalAsync(context);
                },
            };

            // The public demo replaces all users every night: the cookie of a user that is gone ends, instead of a signed-in visitor without
            // an account. Chained in front of the other checks, never instead of them.
            if (demo)
            {
                var check = options.Events.OnValidatePrincipal;
                options.Events.OnValidatePrincipal = async context =>
                {
                    await Business.Demo.DemoSignIn.EndWhenIssuedBeforeReset(context);
                    if (context.Principal is not null)
                        await check(context);
                };
            }
        });
    }
}
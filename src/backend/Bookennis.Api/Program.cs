using Bookennis.Api.Business.Clubhouse;
using Bookennis.Api.Business.CourtSales;
using Bookennis.Api.Business.Notifications;
using Bookennis.Api.Business.Payments;
using Bookennis.Api.Business.Push;
using Bookennis.Api.Config;
using Bookennis.Api.Data;
using Bookennis.Api.Infrastructure.Configuration;
using Bookennis.Api.Infrastructure.Configuration.Hangfire;
using Bookennis.Api.Infrastructure.Swagger;
using Bookennis.Api.Infrastructure.Tenant;
using Fusonic.Extensions.AspNetCore.Http;
using Fusonic.Extensions.Email;
using Hangfire;
using Microsoft.Extensions.Options;
using SimpleInjector;
using SimpleInjector.Lifestyles;

#pragma warning disable CA1852

var builder = WebApplication.CreateBuilder(args);

var container = new Container();
container.Options.DefaultScopedLifestyle = new AsyncScopedLifestyle();
container.Options.DefaultLifestyle = Lifestyle.Scoped;

var services = builder.Services;

//AppSettings
var configuration = builder.Configuration;
services.Configure<AppSettings>(configuration);
var appSettings = configuration.Get<AppSettings>()!;
services.AddSingleton(sp => sp.GetRequiredService<IOptions<EmailOptions>>().Value);

//Use Services
builder.AddSerilog();
builder.AddDatabase(appSettings);
builder.AddIdentityAndAuthentication();
builder.AddAuthorization();
builder.AddControllerRouting();
builder.AddHangfire(appSettings, container);
builder.AddSimpleInjector(container, appSettings);
builder.AddSecurityHeaders();
builder.AddRateLimiting();
builder.Services.AddHealthChecks().AddDbContextCheck<AppDbContext>();
builder.Services.AddControllersWithViews();
builder.Services.AddRazorPages();

var app = builder.Build();
SimpleInjectorUseOptionsAspNetCoreExtensions.UseSimpleInjector(app, container);

// First of all: the client IP and the scheme come from the reverse proxy (X-Forwarded-For/-Proto), needed for the per-IP
// rate limits and for knowing that a request was HTTPS (secure cookies, HSTS)
app.UseForwardedHeaders();

// Before everything else so the headers are applied to every response, including ones later
// middleware (e.g. static files) may short-circuit. Also covers HSTS for HTTPS
// responses, so the app doesn't need its own app.UseHsts() call.
app.UseSecurityHeaders();

// The public demo stays out of search engines
if (appSettings.Demo.Enabled)
{
    app.Use(async (context, next) =>
    {
        context.Response.Headers["X-Robots-Tag"] = "noindex, nofollow";
        await next();
    });
}

// Configure the HTTP request pipeline.
// The OpenAPI document of what a club API key can do is public. The document with all endpoints only exists in Development.
// It may be read from any website (it is public and needs no sign-in), e.g. by the API reference on the landing page.
// So may the price list (GET only, it tells nothing about clubs), for the price page of the landing page.
app.Use(async (context, next) =>
{
    if (context.Request.Path.Equals(ClubApiDocument.Url, StringComparison.OrdinalIgnoreCase)
        || (HttpMethods.IsGet(context.Request.Method) && context.Request.Path.Equals("/api/Billing/catalog", StringComparison.OrdinalIgnoreCase)))
        context.Response.Headers.AccessControlAllowOrigin = "*";

    await next();
});
app.UseSwagger(c => c.RouteTemplate = ClubApiDocument.RouteTemplate);

if (app.Environment.IsDevelopment())
{
    app.UseWebAssemblyDebugging();

    // The interactive API description is only exposed locally, not in production
    app.UseSwaggerUI(c =>
    {
        c.SwaggerEndpoint(url: $"/api/openapi/{ClubApiDocument.AllEndpointsName}.json", name: "All endpoints");
        c.SwaggerEndpoint(url: ClubApiDocument.Url, name: "Club API (API keys)");
    });
}

//maybe this: https://github.com/dotnet/runtime/issues/23801
app.UseHttpsRedirection();

// Intercept BEFORE UseBlazorFrameworkFiles so non-fingerprinted assets always get
// no-cache — including index.html, which UseBlazorFrameworkFiles serves for "/" and
// which our later UseStaticFiles never gets a chance to touch.
// Using OnStarting ensures the header is written AFTER the file middleware runs,
// so it wins even if the file middleware also sets Cache-Control.
app.Use(async (context, next) =>
{
    var path = context.Request.Path.Value ?? "";
    // Fingerprinted _framework/* files are safe to cache forever — leave them alone.
    if (!path.StartsWith("/_framework", StringComparison.OrdinalIgnoreCase) &&
        !path.StartsWith("/_content", StringComparison.OrdinalIgnoreCase))
    {
        context.Response.OnStarting(() =>
        {
            context.Response.Headers.CacheControl = "no-cache";
            return Task.CompletedTask;
        });
    }
    await next();
});

app.UseAppVersionHeader();

app.UseBlazorFrameworkFiles();

// Non-fingerprinted static assets (js-helpers.js, index.html, etc.) must revalidate on
// every request so browsers never serve stale code after a deployment.
// Blazor framework files (_framework/*) are excluded — they are content-addressed and
// already carry Cache-Control: max-age=31536000, immutable from UseBlazorFrameworkFiles().
var appStaticFileOptions = new StaticFileOptions
{
    OnPrepareResponse = ctx =>
    {
        ctx.Context.Response.Headers.CacheControl = "no-cache";
    }
};

app.UseStaticFiles(appStaticFileOptions);

app.UseIgnorePaths("/swagger");

app.UseRouting();

// A signed-in browser only writes from the app itself, not from another site or subdomain
app.UseSameOriginWrites();

app.UseAuthentication();
app.UseMiddleware<MultiTenantServiceMiddleware>(container);
app.UseAuthorization();
app.UseRateLimiter();

app.UseCors();

app.MapRazorPages();

app.MapControllers();

// Anonymous liveness/readiness probe for the hosting environment (checks the database connection)
app.MapHealthChecks("/health").AllowAnonymous();

//app.Map(
//    "api/{**slug}",
//    (HttpContext ctx) =>
//    {
//        ctx.Response.StatusCode = StatusCodes.Status404NotFound;
//        return Task.CompletedTask;
//    }
//);

app.UseHangfireDashboard(options: new DashboardOptions
{
    Authorization = new[] { new AdminRoleAuthorizationFilter() }
});

app.MapFallbackToFile("{**slug}", "index.html", appStaticFileOptions);

// Reminders (push and email) for bookings and club events that start soon
var recurringJobs = app.Services.GetRequiredService<IRecurringJobManager>();
recurringJobs.AddOrUpdate<BookingReminderJob>(BookingReminderJob.JobId, job => job.Run(), BookingReminderJob.Schedule);
recurringJobs.AddOrUpdate<ClubEventReminderJob>(ClubEventReminderJob.JobId, job => job.Run(), ClubEventReminderJob.Schedule);

// Team matches: members who have not said whether they can play
recurringJobs.AddOrUpdate<Bookennis.Api.Business.Teams.TeamMatchReminderJob>(Bookennis.Api.Business.Teams.TeamMatchReminderJob.JobId, job => job.Run(), Bookennis.Api.Business.Teams.TeamMatchReminderJob.Schedule);

// Stripe events the webhook missed, e.g. while the app was down
recurringJobs.AddOrUpdate<StripeEventRecoveryJob>(StripeEventRecoveryJob.JobId, job => job.Run(), StripeEventRecoveryJob.Schedule);

// Court time that was held for a buyer who did not pay in time
recurringJobs.AddOrUpdate<CourtPurchaseHoldReleaseJob>(CourtPurchaseHoldReleaseJob.JobId, job => job.Run(), CourtPurchaseHoldReleaseJob.Schedule);

// Closes the payment pages of clubhouse tabs that ran out (asks SumUp first) and catches payments whose webhook did not arrive
recurringJobs.AddOrUpdate<ClubhouseTabPaymentJob>(ClubhouseTabPaymentJob.JobId, job => job.Run(), ClubhouseTabPaymentJob.Schedule);

// The automatic entries of the clubs' accounting: what was paid becomes a suggestion (or an entry), club by club
recurringJobs.AddOrUpdate<Bookennis.Api.Business.Accounting.AccountingAutomationJob>(Bookennis.Api.Business.Accounting.AccountingAutomationJob.JobId, job => job.Run(), Bookennis.Api.Business.Accounting.AccountingAutomationJob.Schedule);

// The weather forecast of the clubs with a location (MET Norway), every club in its own job once the last answer expired
recurringJobs.AddOrUpdate<Bookennis.Api.Business.Weather.WeatherRefreshJob>(Bookennis.Api.Business.Weather.WeatherRefreshJob.JobId, job => job.Run(), Bookennis.Api.Business.Weather.WeatherRefreshJob.Schedule);

// What the clubs pay the platform: usage snapshots, renewals in January, invoices that did not reach Stripe yet
recurringJobs.AddOrUpdate<Bookennis.Api.Business.Billing.ClubBillingJob>(Bookennis.Api.Business.Billing.ClubBillingJob.JobId, job => job.Run(), Bookennis.Api.Business.Billing.ClubBillingJob.Schedule, new RecurringJobOptions { TimeZone = Bookennis.Domain.Clubs.ClubTimeZone.Default });
// The new year of a subscription right after the club's midnight, so its purchased basis does not run out and lock the club until the nightly run
recurringJobs.AddOrUpdate<Bookennis.Api.Business.Billing.ClubBillingJob>(Bookennis.Api.Business.Billing.ClubBillingJob.RenewalJobId, job => job.RunRenewals(), Bookennis.Api.Business.Billing.ClubBillingJob.RenewalSchedule);

// The platform administrators are the accounts of Platform__AdministratorEmails, nobody makes one in the app: after every start and every hour
recurringJobs.AddOrUpdate<Bookennis.Api.Business.Admin.PlatformAdministratorsJob>(Bookennis.Api.Business.Admin.PlatformAdministratorsJob.JobId, job => job.Run(), Bookennis.Api.Business.Admin.PlatformAdministratorsJob.Schedule);
recurringJobs.Trigger(Bookennis.Api.Business.Admin.PlatformAdministratorsJob.JobId);

// The release notes of this build ("What's new") become drafts for the admin panel: after every start
recurringJobs.AddOrUpdate<Bookennis.Api.Business.WhatsNew.ReleaseNotesImportJob>(Bookennis.Api.Business.WhatsNew.ReleaseNotesImportJob.JobId, job => job.Run(), Bookennis.Api.Business.WhatsNew.ReleaseNotesImportJob.Schedule);
recurringJobs.Trigger(Bookennis.Api.Business.WhatsNew.ReleaseNotesImportJob.JobId);

// Audit entries older than the retention period
recurringJobs.AddOrUpdate<Bookennis.Api.Infrastructure.Audit.AuditRetentionJob>(Bookennis.Api.Infrastructure.Audit.AuditRetentionJob.JobId, job => job.Run(), Bookennis.Api.Infrastructure.Audit.AuditRetentionJob.Schedule);

// The public demo wipes and fills its database every night
if (appSettings.Demo.Enabled)
    recurringJobs.AddOrUpdate<Bookennis.Api.Business.Demo.DemoResetJob>(Bookennis.Api.Business.Demo.DemoResetJob.JobId, job => job.Run(), Bookennis.Api.Business.Demo.DemoResetJob.Schedule(appSettings.Demo), new RecurringJobOptions { TimeZone = Bookennis.Domain.Clubs.ClubTimeZone.Default });
else
    recurringJobs.RemoveIfExists(Bookennis.Api.Business.Demo.DemoResetJob.JobId);

container.Verify();

app.Run();

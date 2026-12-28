using Bookennis.Client.Services.HttpClients.MemberImport;
using Bookennis.Client.Services.HttpClients.ClubRegistration;
using Bookennis.Client.Services.HttpClients.Billing;
using Bookennis.Client.Services.HttpClients.Demo;
using Bookennis.Client.Services.HttpClients.Permissions;
using Bookennis.Client.Services.HttpClients.Search;
using Bookennis.Client.Services.HttpClients.Weather;
using Bookennis.Client.Services.HttpClients.Profile;
using Bookennis.Client.Services.HttpClients.Family;
using Bookennis.Client.Services;
using Bookennis.Client.Services.HttpClients;
using Bookennis.Client.Services.HttpClients.Admin;
using Bookennis.Client.Services.HttpClients.Badges;
using Bookennis.Client.Services.HttpClients.Bookings;
using Bookennis.Client.Services.HttpClients.ClubProfile;
using Bookennis.Client.Services.HttpClients.Clubs;
using Bookennis.Client.Services.HttpClients.Members;
using Bookennis.Client.Services.HttpClients.Notifications;
using Bookennis.Client.Services.HttpClients.Account;
using Bookennis.Client.Services.HttpClients.Statistics;
using Bookennis.Client.Services.HttpClients.Leaderboards;
using Bookennis.Client.Services.HttpClients.Wrapped;
using Microsoft.AspNetCore.Components;
using Bookennis.Client.Services.HttpClients.ClubAnnouncements;
using Bookennis.Client.Services.HttpClients.ClubEvents;
using Bookennis.Client.Services.HttpClients.CourtBlockings;
using Bookennis.Client.Services.HttpClients.Accounting;
using Bookennis.Client.Services.HttpClients.Clubhouse;
using Bookennis.Client.Services.HttpClients.PlayRequests;
using Bookennis.Client.Services.HttpClients.Teams;
using Bookennis.Client.Services.HttpClients.CourtSales;
using Bookennis.Client.Services.HttpClients.Memberships;
using Bookennis.Client.Services.HttpClients.SubscriptionPlans;
using Bookennis.Client.Services.HttpClients.ClubApiKeys;
using Bookennis.Client.Services.HttpClients.Support;
using Bookennis.Client.Services.HttpClients.ClubEmailTemplates;
using Bookennis.Client.Services.HttpClients.Legal;
using Bookennis.Client.Services.HttpClients.Push;

namespace Bookennis.Client.Infrastructure.Configuration;

public static class AddHttpClients
{
    /// <summary>A client for a controller of the current club: <c>api/Clubs/{clubId}/{controller}/</c>.</summary>
    private static void AddClubHttpClient<TClient, TImplementation>(this IServiceCollection services, string controller)
        where TClient : class
        where TImplementation : class, TClient
        => services
           .AddHttpClient<TClient, TImplementation>(
                (serviceProvider, client) =>
                {
                    var apiUrl = serviceProvider.GetRequiredService<NavigationManager>().BaseApiUrl();
                    client.BaseAddress = new Uri(apiUrl! + $"Clubs/{TenantDelegatingHandler.TenantPlaceholder}/{controller}/");
                }
            )
           .AddHttpMessageHandler<TenantDelegatingHandler>()
           .AddHttpMessageHandler<RedirectToLoginOnUnauthorizedHandler>();

    public static void ConfigureHttpClients(this IServiceCollection services)
    {
        services.AddScoped<RedirectToLoginOnUnauthorizedHandler>();
        services.AddScoped<TenantDelegatingHandler>();
        services.AddHttpClient<IAccountHttpClient, AccountHttpClient>(
            (serviceProvider, client) =>
            {
                var apiUrl = serviceProvider.GetRequiredService<NavigationManager>().BaseApiUrl();
                client.BaseAddress = new Uri(apiUrl! + "Account/");
            }
        );

        services
            .AddHttpClient<IClubRegistrationHttpClient, ClubRegistrationHttpClient>(
                (serviceProvider, client) =>
                {
                    var apiUrl = serviceProvider.GetRequiredService<NavigationManager>().BaseApiUrl();
                    client.BaseAddress = new Uri(apiUrl! + "ClubRegistration");
                }
            )
            .AddHttpMessageHandler<RedirectToLoginOnUnauthorizedHandler>();

        services
            .AddHttpClient<IProfileHttpClient, ProfileHttpClient>(
                (serviceProvider, client) =>
                {
                    var apiUrl = serviceProvider.GetRequiredService<NavigationManager>().BaseApiUrl();
                    client.BaseAddress = new Uri(apiUrl! + "Profile/");
                }
            )
            .AddHttpMessageHandler<RedirectToLoginOnUnauthorizedHandler>();

        services
            .AddHttpClient<INotificationPreferencesHttpClient, NotificationPreferencesHttpClient>(
                (serviceProvider, client) =>
                {
                    var apiUrl = serviceProvider.GetRequiredService<NavigationManager>().BaseApiUrl();
                    client.BaseAddress = new Uri(apiUrl!);
                }
            )
            .AddHttpMessageHandler<RedirectToLoginOnUnauthorizedHandler>();

        services
            .AddHttpClient<IPushHttpClient, PushHttpClient>(
                (serviceProvider, client) =>
                {
                    var apiUrl = serviceProvider.GetRequiredService<NavigationManager>().BaseApiUrl();
                    client.BaseAddress = new Uri(apiUrl! + "Push/");
                }
            );

        services
            .AddHttpClient<IDemoHttpClient, DemoHttpClient>(
                (serviceProvider, client) =>
                {
                    var apiUrl = serviceProvider.GetRequiredService<NavigationManager>().BaseApiUrl();
                    client.BaseAddress = new Uri(apiUrl!);
                }
            );

        services
            .AddHttpClient<ILegalHttpClient, LegalHttpClient>(
                (serviceProvider, client) =>
                {
                    var apiUrl = serviceProvider.GetRequiredService<NavigationManager>().BaseApiUrl();
                    client.BaseAddress = new Uri(apiUrl!);
                }
            );

        services
           .AddHttpClient<IClubProfileHttpClient, ClubProfileHttpClient>(
                (serviceProvider, client) =>
                {
                    var apiUrl = serviceProvider.GetRequiredService<NavigationManager>().BaseApiUrl();
                    client.BaseAddress = new Uri(apiUrl! + $"Clubs/{TenantDelegatingHandler.TenantPlaceholder}/ClubProfile/");
                }
            )
           .AddHttpMessageHandler<TenantDelegatingHandler>()
           .AddHttpMessageHandler<RedirectToLoginOnUnauthorizedHandler>();

        services
            .AddHttpClient<IBookingsHttpClient, BookingsHttpClient>(
                (serviceProvider, client) =>
                {
                    var apiUrl = serviceProvider.GetRequiredService<NavigationManager>().BaseApiUrl();
                    client.BaseAddress = new Uri(apiUrl! + $"Clubs/{TenantDelegatingHandler.TenantPlaceholder}/Bookings/");
                }
            )
            .AddHttpMessageHandler<TenantDelegatingHandler>()
            .AddHttpMessageHandler<RedirectToLoginOnUnauthorizedHandler>();

        services
            .AddHttpClient<IClubsHttpClient, ClubsHttpClient>(
                (serviceProvider, client) =>
                {
                    var apiUrl = serviceProvider.GetRequiredService<NavigationManager>().BaseApiUrl();
                    client.BaseAddress = new Uri(apiUrl! + $"Clubs/{TenantDelegatingHandler.TenantPlaceholder}/");
                }
            )
            .AddHttpMessageHandler<TenantDelegatingHandler>()
            .AddHttpMessageHandler<RedirectToLoginOnUnauthorizedHandler>();

        services
           .AddHttpClient<IMemberHttpService, MemberHttpService>(
                (serviceProvider, client) =>
                {
                    var apiUrl = serviceProvider.GetRequiredService<NavigationManager>().BaseApiUrl();
                    client.BaseAddress = new Uri(apiUrl! + $"Clubs/{TenantDelegatingHandler.TenantPlaceholder}/Members/");
                }
            )
           .AddHttpMessageHandler<TenantDelegatingHandler>()
           .AddHttpMessageHandler<RedirectToLoginOnUnauthorizedHandler>();

        services
           .AddHttpClient<IFamiliesHttpClient, FamiliesHttpClient>(
                (serviceProvider, client) =>
                {
                    var apiUrl = serviceProvider.GetRequiredService<NavigationManager>().BaseApiUrl();
                    client.BaseAddress = new Uri(apiUrl! + $"Clubs/{TenantDelegatingHandler.TenantPlaceholder}/Families/");
                }
            )
           .AddHttpMessageHandler<TenantDelegatingHandler>()
           .AddHttpMessageHandler<RedirectToLoginOnUnauthorizedHandler>();

        services
           .AddHttpClient<IAdminHttpClient, AdminHttpClient>(
                (serviceProvider, client) =>
                {
                    var apiUrl = serviceProvider.GetRequiredService<NavigationManager>().BaseApiUrl();
                    client.BaseAddress = new Uri(apiUrl! + "Admin/");
                }
            )
           .AddHttpMessageHandler<RedirectToLoginOnUnauthorizedHandler>();

        services
           .AddHttpClient<Bookennis.Client.Services.HttpClients.WhatsNew.IAdminReleasesHttpClient, Bookennis.Client.Services.HttpClients.WhatsNew.AdminReleasesHttpClient>(
                (serviceProvider, client) =>
                {
                    var apiUrl = serviceProvider.GetRequiredService<NavigationManager>().BaseApiUrl();
                    client.BaseAddress = new Uri(apiUrl! + "Admin/Releases/");
                }
            )
           .AddHttpMessageHandler<RedirectToLoginOnUnauthorizedHandler>();

        services
           .AddHttpClient<Bookennis.Client.Services.HttpClients.WhatsNew.IWhatsNewHttpClient, Bookennis.Client.Services.HttpClients.WhatsNew.WhatsNewHttpClient>(
                (serviceProvider, client) =>
                {
                    var apiUrl = serviceProvider.GetRequiredService<NavigationManager>().BaseApiUrl();
                    client.BaseAddress = new Uri(apiUrl!);
                }
            )
           .AddHttpMessageHandler<RedirectToLoginOnUnauthorizedHandler>();

        services
           .AddHttpClient<IAdminSupportHttpClient, AdminSupportHttpClient>(
                (serviceProvider, client) =>
                {
                    var apiUrl = serviceProvider.GetRequiredService<NavigationManager>().BaseApiUrl();
                    client.BaseAddress = new Uri(apiUrl! + "Admin/SupportRequests/");
                }
            )
           .AddHttpMessageHandler<RedirectToLoginOnUnauthorizedHandler>();

        services
           .AddHttpClient<IAuditHttpClient, AuditHttpClient>(
                (serviceProvider, client) =>
                {
                    var apiUrl = serviceProvider.GetRequiredService<NavigationManager>().BaseApiUrl();
                    client.BaseAddress = new Uri(apiUrl! + "Admin/Audit/");
                }
            )
           .AddHttpMessageHandler<RedirectToLoginOnUnauthorizedHandler>();

        services
           .AddHttpClient<IStatisticsHttpClient, StatisticsHttpClient>(
                (serviceProvider, client) =>
                {
                    var apiUrl = serviceProvider.GetRequiredService<NavigationManager>().BaseApiUrl();
                    client.BaseAddress = new Uri(apiUrl! + $"Clubs/{TenantDelegatingHandler.TenantPlaceholder}/Statistics/");
                }
            )
           .AddHttpMessageHandler<TenantDelegatingHandler>()
           .AddHttpMessageHandler<RedirectToLoginOnUnauthorizedHandler>();

        services
           .AddHttpClient<IWrappedHttpClient, WrappedHttpClient>(
                (serviceProvider, client) =>
                {
                    var apiUrl = serviceProvider.GetRequiredService<NavigationManager>().BaseApiUrl();
                    client.BaseAddress = new Uri(apiUrl! + $"Clubs/{TenantDelegatingHandler.TenantPlaceholder}/Wrapped/");
                }
            )
           .AddHttpMessageHandler<TenantDelegatingHandler>()
           .AddHttpMessageHandler<RedirectToLoginOnUnauthorizedHandler>();

        services
           .AddHttpClient<ITeamsHttpClient, TeamsHttpClient>(
                (serviceProvider, client) =>
                {
                    var apiUrl = serviceProvider.GetRequiredService<NavigationManager>().BaseApiUrl();
                    client.BaseAddress = new Uri(apiUrl! + $"Clubs/{TenantDelegatingHandler.TenantPlaceholder}/Teams/");
                }
            )
           .AddHttpMessageHandler<TenantDelegatingHandler>()
           .AddHttpMessageHandler<RedirectToLoginOnUnauthorizedHandler>();

        services
           .AddHttpClient<IPlayRequestsHttpClient, PlayRequestsHttpClient>(
                (serviceProvider, client) =>
                {
                    var apiUrl = serviceProvider.GetRequiredService<NavigationManager>().BaseApiUrl();
                    client.BaseAddress = new Uri(apiUrl! + $"Clubs/{TenantDelegatingHandler.TenantPlaceholder}/PlayRequests/");
                }
            )
           .AddHttpMessageHandler<TenantDelegatingHandler>()
           .AddHttpMessageHandler<RedirectToLoginOnUnauthorizedHandler>();

        services
           .AddHttpClient<IPlayerGroupsHttpClient, PlayerGroupsHttpClient>(
                (serviceProvider, client) =>
                {
                    var apiUrl = serviceProvider.GetRequiredService<NavigationManager>().BaseApiUrl();
                    client.BaseAddress = new Uri(apiUrl! + $"Clubs/{TenantDelegatingHandler.TenantPlaceholder}/PlayerGroups/");
                }
            )
           .AddHttpMessageHandler<TenantDelegatingHandler>()
           .AddHttpMessageHandler<RedirectToLoginOnUnauthorizedHandler>();

        services
           .AddHttpClient<IClubEventsHttpClient, ClubEventsHttpClient>(
                (serviceProvider, client) =>
                {
                    var apiUrl = serviceProvider.GetRequiredService<NavigationManager>().BaseApiUrl();
                    client.BaseAddress = new Uri(apiUrl! + $"Clubs/{TenantDelegatingHandler.TenantPlaceholder}/ClubEvents/");
                }
            )
           .AddHttpMessageHandler<TenantDelegatingHandler>()
           .AddHttpMessageHandler<RedirectToLoginOnUnauthorizedHandler>();

        services
           .AddHttpClient<ICourtBlockingsHttpClient, CourtBlockingsHttpClient>(
                (serviceProvider, client) =>
                {
                    var apiUrl = serviceProvider.GetRequiredService<NavigationManager>().BaseApiUrl();
                    client.BaseAddress = new Uri(apiUrl! + $"Clubs/{TenantDelegatingHandler.TenantPlaceholder}/CourtBlockings/");
                }
            )
           .AddHttpMessageHandler<TenantDelegatingHandler>()
           .AddHttpMessageHandler<RedirectToLoginOnUnauthorizedHandler>();

        services.AddClubHttpClient<IMembershipPlansHttpClient, MembershipPlansHttpClient>("MembershipPlans");
        services.AddClubHttpClient<IMembershipsHttpClient, MembershipsHttpClient>("Memberships");
        services.AddClubHttpClient<IMembershipPaymentsHttpClient, MembershipPaymentsHttpClient>("MembershipPayments");
        services.AddClubHttpClient<ICourtSalesHttpClient, CourtSalesHttpClient>("CourtSales");
        services.AddClubHttpClient<IClubhouseHttpClient, ClubhouseHttpClient>("Clubhouse");
        services.AddClubHttpClient<IWeatherHttpClient, WeatherHttpClient>("Weather");
        services.AddClubHttpClient<IPermissionsHttpClient, PermissionsHttpClient>("Permissions");
        services.AddClubHttpClient<ISearchHttpClient, SearchHttpClient>("Search");
        services.AddClubHttpClient<IMemberImportHttpClient, MemberImportHttpClient>("MemberImport");
        services.AddClubHttpClient<IAccountingHttpClient, AccountingHttpClient>("Accounting");
        services.AddClubHttpClient<IExpenseClaimsHttpClient, ExpenseClaimsHttpClient>("ExpenseClaims");
        services.AddClubHttpClient<IPaymentAccountHttpClient, PaymentAccountHttpClient>("Payments");
        services.AddClubHttpClient<IBillingHttpClient, BillingHttpClient>("Billing");

        // The prices of the platform: anonymous (public price page)
        services
            .AddHttpClient<IPublicBillingHttpClient, PublicBillingHttpClient>(
                (serviceProvider, client) =>
                {
                    var apiUrl = serviceProvider.GetRequiredService<NavigationManager>().BaseApiUrl();
                    client.BaseAddress = new Uri(apiUrl!);
                }
            );

        services
           .AddHttpClient<IAdminBillingHttpClient, AdminBillingHttpClient>(
                (serviceProvider, client) =>
                {
                    var apiUrl = serviceProvider.GetRequiredService<NavigationManager>().BaseApiUrl();
                    client.BaseAddress = new Uri(apiUrl! + "Admin/Billing/");
                }
            )
           .AddHttpMessageHandler<RedirectToLoginOnUnauthorizedHandler>();

        services
           .AddHttpClient<ISupportHttpClient, SupportHttpClient>(
                (serviceProvider, client) =>
                {
                    var apiUrl = serviceProvider.GetRequiredService<NavigationManager>().BaseApiUrl();
                    client.BaseAddress = new Uri(apiUrl! + $"Clubs/{TenantDelegatingHandler.TenantPlaceholder}/Support");
                }
            )
           .AddHttpMessageHandler<TenantDelegatingHandler>()
           .AddHttpMessageHandler<RedirectToLoginOnUnauthorizedHandler>();

        services
           .AddHttpClient<IClubApiKeysHttpClient, ClubApiKeysHttpClient>(
                (serviceProvider, client) =>
                {
                    var apiUrl = serviceProvider.GetRequiredService<NavigationManager>().BaseApiUrl();
                    client.BaseAddress = new Uri(apiUrl! + $"Clubs/{TenantDelegatingHandler.TenantPlaceholder}/ClubApiKeys/");
                }
            )
           .AddHttpMessageHandler<TenantDelegatingHandler>()
           .AddHttpMessageHandler<RedirectToLoginOnUnauthorizedHandler>();

        services
           .AddHttpClient<IClubAnnouncementsHttpClient, ClubAnnouncementsHttpClient>(
                (serviceProvider, client) =>
                {
                    var apiUrl = serviceProvider.GetRequiredService<NavigationManager>().BaseApiUrl();
                    client.BaseAddress = new Uri(apiUrl! + $"Clubs/{TenantDelegatingHandler.TenantPlaceholder}/ClubAnnouncements/");
                }
            )
           .AddHttpMessageHandler<TenantDelegatingHandler>()
           .AddHttpMessageHandler<RedirectToLoginOnUnauthorizedHandler>();

        services
           .AddHttpClient<ISubscriptionPlansHttpClient, SubscriptionPlansHttpClient>(
                (serviceProvider, client) =>
                {
                    var apiUrl = serviceProvider.GetRequiredService<NavigationManager>().BaseApiUrl();
                    client.BaseAddress = new Uri(apiUrl! + $"Clubs/{TenantDelegatingHandler.TenantPlaceholder}/SubscriptionPlans/");
                }
            )
           .AddHttpMessageHandler<TenantDelegatingHandler>()
           .AddHttpMessageHandler<RedirectToLoginOnUnauthorizedHandler>();

        services
           .AddHttpClient<IClubEmailTemplatesHttpClient, ClubEmailTemplatesHttpClient>(
                (serviceProvider, client) =>
                {
                    var apiUrl = serviceProvider.GetRequiredService<NavigationManager>().BaseApiUrl();
                    client.BaseAddress = new Uri(apiUrl! + $"Clubs/{TenantDelegatingHandler.TenantPlaceholder}/ClubEmailTemplates/");
                }
            )
           .AddHttpMessageHandler<TenantDelegatingHandler>()
           .AddHttpMessageHandler<RedirectToLoginOnUnauthorizedHandler>();

        services
           .AddHttpClient<ILeaderboardHttpClient, LeaderboardHttpClient>(
                (serviceProvider, client) =>
                {
                    var apiUrl = serviceProvider.GetRequiredService<NavigationManager>().BaseApiUrl();
                    client.BaseAddress = new Uri(apiUrl! + $"Clubs/{TenantDelegatingHandler.TenantPlaceholder}/Leaderboards/");
                }
            )
           .AddHttpMessageHandler<TenantDelegatingHandler>()
           .AddHttpMessageHandler<RedirectToLoginOnUnauthorizedHandler>();

        services
           .AddHttpClient<IBadgesHttpClient, BadgesHttpClient>(
                (serviceProvider, client) =>
                {
                    var apiUrl = serviceProvider.GetRequiredService<NavigationManager>().BaseApiUrl();
                    client.BaseAddress = new Uri(apiUrl! + $"Clubs/{TenantDelegatingHandler.TenantPlaceholder}/");
                }
            )
           .AddHttpMessageHandler<TenantDelegatingHandler>()
           .AddHttpMessageHandler<RedirectToLoginOnUnauthorizedHandler>();
    }
}

using Bookennis.Api.Business.Weather;
using Bookennis.Api.Business.Badges;
using Bookennis.Api.Business.ClubEmails;
using Bookennis.Api.Business.Clubhouse;
using Bookennis.Api.Business.Clubhouse.SumUp;
using Bookennis.Api.Business.CourtSales;
using Bookennis.Api.Business.Memberships;
using Bookennis.Api.Business.Notifications;
using Bookennis.Api.Business.Payments;
using Bookennis.Api.Business.Payments.Stripe;
using Bookennis.Api.Business.PlayRequests;
using Bookennis.Api.Business.Push;
using Bookennis.Api.Business.Teams;
using Bookennis.Api.Data;
using Bookennis.Api.Infrastructure.Audit;
using Bookennis.Api.Infrastructure.Tenant;
using Bookennis.Domain.Bookings;
using Bookennis.Domain.SubscriptionPlans;
using Fusonic.Extensions.AspNetCore.Http;
using Fusonic.Extensions.Common.Security;
using SimpleInjector;

namespace Bookennis.Api.Infrastructure.Configuration.ContainerRegistrations;

public static class ServicesConfiguration
{
    public static void AddServices(this Container container)
    {
        container.Register<IDomainEventDispatcher, DomainEventDispatcher>();
        container.Register<IUserAccessor, HttpContextUserAccessor>();
        container.Register<IUserLanguageAccessor, UserLanguageAccessor>();
        container.Register<IAuditContext, AuditContext>();
        container.Register<IAuditWriter, AuditWriter>();
        container.Register<Business.Account.IFailedPasswordAttempts, Business.Account.FailedPasswordAttempts>();
        container.Register<AuditRetentionJob>();

        container.Register<ITenantService, TenantService>();
        container.Register<MultiTenantServiceMiddleware>();

        container.Register<IBookingDomainService, BookingDomainService>();
        container.Register<IBadgeProgressionService, BadgeProgressionService>();
        container.Register<ISubscriptionScheduler, SubscriptionScheduler>();
        container.RegisterSingleton<IClubEmailRenderer, ClubEmailRenderer>();

        container.RegisterSingleton<IPushSender, WebPushSender>();
        container.Register<IPushNotificationService, PushNotificationService>();
        container.Register<IBookingPushNotifier, BookingPushNotifier>();
        container.Register<IPlayRequestPushNotifier, PlayRequestPushNotifier>();
        container.Register<ITeamPracticePushNotifier, TeamPracticePushNotifier>();
        container.Register<ITeamMatchPushNotifier, TeamMatchPushNotifier>();
        container.Register<Business.Accounting.IExpenseClaimPushNotifier, Business.Accounting.ExpenseClaimPushNotifier>();
        container.RegisterSingleton<Business.Accounting.IReceiptReader, Business.Accounting.BedrockReceiptReader>();
        container.RegisterSingleton<Business.Accounting.ReceiptReadingQuota>();
        container.Register<IBookingEmailNotifier, BookingEmailNotifier>();
        container.Register<IClubEventNotifier, ClubEventNotifier>();
        container.RegisterSingleton<IStripeGateway, StripeGateway>();
        container.RegisterSingleton<Business.Billing.Stripe.IStripeBillingGateway, Business.Billing.Stripe.StripeBillingGateway>();
        container.Register<Business.Billing.IBillingNotifier, Business.Billing.BillingNotifier>();
        container.Register<Business.Clubs.IClubRegistrationNotifier, Business.Clubs.ClubRegistrationNotifier>();
        container.Register<IPaymentAvailability, PaymentAvailability>();
        container.Register<IMembershipCheckout, MembershipCheckout>();
        container.Register<IMembershipFulfillment, MembershipFulfillment>();
        container.Register<IMembershipSettlement, MembershipSettlement>();
        container.Register<IMembershipNotifier, MembershipNotifier>();
        container.Register<ICourtPurchaseSettlement, CourtPurchaseSettlement>();
        container.Register<ICourtPurchaseNotifier, CourtPurchaseNotifier>();
        container.RegisterSingleton<ISumUpGateway, SumUpGateway>();
        // The second constructor is for tests (canned answers)
        container.RegisterSingleton<IWeatherProvider>(() => new MetNorwayWeatherProvider(container.GetInstance<Bookennis.Api.Config.AppSettings>()));
        container.RegisterSingleton<SumUpTokenProtector>();
        container.RegisterSingleton<SumUpOAuthState>();
        container.Register<ISumUpTokenRefresher, SumUpTokenRefresher>();
        container.Register<ISumUpAccessTokens, SumUpAccessTokens>();
        container.Register<IClubhouseTabPaymentSettlement, ClubhouseTabPaymentSettlement>();
        container.Register<IClubhouseTabPaymentNotifier, ClubhouseTabPaymentNotifier>();
        container.Register<BookingReminderJob>();
        container.Register<ClubEventReminderJob>();
        container.Register<Bookennis.Api.Business.Teams.TeamMatchReminderJob>();
        container.Register<StripeEventRecoveryJob>();
        container.Register<CourtPurchaseHoldReleaseJob>();
        container.Register<Business.Billing.ClubBillingJob>();
        container.Register<Business.Admin.PlatformAdministratorsJob>();
        container.Register<Business.WhatsNew.ReleaseNotesImportJob>();
        container.RegisterSingleton<Business.WhatsNew.IReleaseNotesSource, Business.WhatsNew.EmbeddedReleaseNotesSource>();
        container.Register<Business.WhatsNew.IProductReleaseNotifier, Business.WhatsNew.ProductReleaseNotifier>();
        container.Register<ClubhouseTabPaymentJob>();
        container.Register<WeatherRefreshJob>();
        container.Register<Bookennis.Api.Business.Demo.DemoReset>();
        container.Register<Bookennis.Api.Business.Demo.DemoResetJob>();
        container.Register<Bookennis.Api.Business.Accounting.AccountingAutomationJob>();
    }
}

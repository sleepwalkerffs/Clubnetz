using Bookennis.Api.Business.Weather;
using Bookennis.Api.Business.Badges;
using Bookennis.Api.Business.ClubEmails;
using Bookennis.Api.Business.CourtSales;
using Bookennis.Api.Business.Memberships;
using Bookennis.Api.Business.Notifications;
using Bookennis.Api.Business.Payments;
using Bookennis.Api.Business.Payments.Stripe;
using Bookennis.Api.Business.PlayRequests;
using Bookennis.Api.Business.Push;
using Bookennis.Api.Config;
using Bookennis.Api.Data;
using Bookennis.Api.Infrastructure;
using Bookennis.Api.Infrastructure.Audit;
using Bookennis.Api.Infrastructure.Authorization;
using Bookennis.Api.Infrastructure.Tenant;
using Bookennis.Domain.Bookings;
using Bookennis.Domain.SubscriptionPlans;
using Bookennis.Domain.Exceptions;
using Bookennis.Domain.User;
using Fusonic.Extensions.AspNetCore.Razor;
using Fusonic.Extensions.Common.Security;
using Fusonic.Extensions.Common.Transactions;
using Fusonic.Extensions.Mediator;
using Fusonic.Extensions.UnitTests.EntityFrameworkCore;
using Fusonic.Extensions.UnitTests.EntityFrameworkCore.Npgsql;
using Fusonic.Extensions.UnitTests.SimpleInjector;
using Hangfire;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using NSubstitute;
using Bookennis.Api.Business.Clubhouse;
using Bookennis.Api.Business.Clubhouse.SumUp;
using Bookennis.Api.Tests.Business.Clubhouse;
using Bookennis.Api.Tests.TestUtils;
using Microsoft.AspNetCore.DataProtection;
using SimpleInjector;

namespace Bookennis.Api.Tests;

public class TestFixture : SimpleInjectorTestFixture
{
    protected sealed override void RegisterCoreDependencies(Container container)
    {
        base.RegisterCoreDependencies(container);

        // Wire up asp.net services
        var services = new ServiceCollection();

        var appSettings = new AppSettings();
        Configuration.Bind(appSettings);
        services.Configure<AppSettings>(Configuration);
        services.AddSingleton(appSettings);

        services.AddSingleton(sp => sp.GetRequiredService<IOptions<JsonOptions>>().Value);

        var env = Substitute.For<IWebHostEnvironment>();
        env.EnvironmentName.Returns(Environments.Development);
        services.AddSingleton(env);

        services.AddLogging();
        services.AddScoped<AuthorizationHandlerService>();

        RegisterDatabase(services);

        services.AddSimpleInjector(
            container,
            setup =>
            {
                setup.AutoCrossWireFrameworkComponents = true;
                setup.AddLogging();

                container.RegisterSingleton(() => Substitute.For<IBackgroundJobClient>());
                container.RegisterSingleton(() => Substitute.For<IRazorViewRenderingService>());
                container.Register(() => Substitute.For<IHttpClientFactory>());

                container.Register<ITransactionScopeHandler, TransactionScopeHandler>();

                // Mediator; the audit decorator as in the app, so every handler test also writes its audit entries
                container.RegisterDecorator(typeof(IRequestHandler<,>), typeof(AuditRequestHandlerDecorator<,>));
                container.RegisterMediator(services, [typeof(AppDbContext).Assembly]);

                // Audit log
                container.Register<IAuditContext, AuditContext>(Lifestyle.Scoped);
                container.Register<IAuditWriter, AuditWriter>(Lifestyle.Scoped);
                container.Register<Bookennis.Api.Business.Account.IFailedPasswordAttempts, Bookennis.Api.Business.Account.FailedPasswordAttempts>(Lifestyle.Scoped);

                // Auth
                container.Register(() => Substitute.For<IDomainEventDispatcher>());
                container.Register<AuthorizationHandlerService>(Lifestyle.Scoped);
                container.Register<IUserLanguageAccessor, UserLanguageAccessor>(Lifestyle.Scoped);
                container.Register(() => Substitute.For<IHttpContextAccessor>(), Lifestyle.Scoped);

                // Services
                // One club per fixture (= per test class), set by TestBase: the handlers see it like in the app, see TestTenantService
                container.RegisterSingleton<TestTenantService>();
                container.Register<ITenantService>(container.GetInstance<TestTenantService>);
                container.RegisterSingleton(() => Substitute.For<IUserAccessor>());

                // DomainServices
                container.RegisterSingleton(() => Substitute.For<IBookingDomainService>());
                container.Register<IBadgeProgressionService, BadgeProgressionService>();
                container.Register<ISubscriptionScheduler, SubscriptionScheduler>();
                container.RegisterSingleton<IClubEmailRenderer, ClubEmailRenderer>();

                // Push notifications: nothing is sent in tests
                container.RegisterSingleton(() => Substitute.For<IPushSender>());
                container.Register<IPushNotificationService, PushNotificationService>();
                container.Register<IBookingPushNotifier, BookingPushNotifier>();
                // Play request handlers only call it; the notifier is tested with PlayRequestPushNotifierTests
                container.RegisterSingleton(() => Substitute.For<IPlayRequestPushNotifier>());
                // Team practice handlers only call it
                container.RegisterSingleton(() => Substitute.For<Bookennis.Api.Business.Teams.ITeamPracticePushNotifier>());
                container.RegisterSingleton(() => Substitute.For<Bookennis.Api.Business.Teams.ITeamMatchPushNotifier>());
                container.RegisterSingleton(() => Substitute.For<Bookennis.Api.Business.Accounting.IExpenseClaimPushNotifier>());
                container.RegisterSingleton(() => Substitute.For<Bookennis.Api.Business.Accounting.IReceiptReader>());
                container.RegisterSingleton<Bookennis.Api.Business.Accounting.ReceiptReadingQuota>();
                // SendEmail has no handler in tests, the emails of deleted bookings are tested with the notifier itself
                container.RegisterSingleton(() => Substitute.For<IBookingEmailNotifier>());
                container.Register<IClubEventNotifier, ClubEventNotifier>();

                // Memberships and payments: Stripe is never called and no email is sent in tests
                container.RegisterSingleton(() => Substitute.For<IStripeGateway>());
                container.RegisterSingleton(() => Substitute.For<Bookennis.Api.Business.Billing.Stripe.IStripeBillingGateway>());
                container.RegisterSingleton(() => Substitute.For<Bookennis.Api.Business.Billing.IBillingNotifier>());
                container.RegisterSingleton(() => Substitute.For<Bookennis.Api.Business.Clubs.IClubRegistrationNotifier>());
                container.RegisterSingleton<Microsoft.Extensions.Caching.Memory.IMemoryCache>(() => new Microsoft.Extensions.Caching.Memory.MemoryCache(new Microsoft.Extensions.Caching.Memory.MemoryCacheOptions()));
                container.RegisterSingleton(() => Substitute.For<IMembershipNotifier>());
                container.Register<IPaymentAvailability, PaymentAvailability>();
                container.Register<IMembershipCheckout, MembershipCheckout>();
                container.Register<IMembershipFulfillment, MembershipFulfillment>();
                container.Register<IMembershipSettlement, MembershipSettlement>();

                // Court sales: no email is sent in tests
                container.RegisterSingleton(() => Substitute.For<ICourtPurchaseNotifier>());
                container.Register<ICourtPurchaseSettlement, CourtPurchaseSettlement>();

                // Clubhouse payments: SumUp is never called and no email is sent in tests; the tokens are encrypted with a throwaway key
                container.RegisterSingleton(() => Substitute.For<ISumUpGateway>());
                container.RegisterSingleton(() => Substitute.For<IClubhouseTabPaymentNotifier>());
                container.RegisterInstance<IDataProtectionProvider>(new EphemeralDataProtectionProvider());
                container.RegisterSingleton<SumUpTokenProtector>();
                container.RegisterSingleton<SumUpOAuthState>();
                container.Register<ISumUpTokenRefresher, InlineSumUpTokenRefresher>();
                container.Register<ISumUpAccessTokens, SumUpAccessTokens>();
                container.Register<IClubhouseTabPaymentSettlement, ClubhouseTabPaymentSettlement>();

                // What's new: no release note files and nobody is told, unless a test builds the handler with its own
                container.RegisterInstance<Bookennis.Api.Business.WhatsNew.IReleaseNotesSource>(new Business.WhatsNew.WhatsNewTestData.Source());
                container.RegisterSingleton(() => Substitute.For<Bookennis.Api.Business.WhatsNew.IProductReleaseNotifier>());

                // Weather: MET Norway is never called in tests
                container.RegisterSingleton(() => Substitute.For<IWeatherProvider>());
            }
        );

        services.AddScoped(_ => container.GetInstance<ITenantService>());
        services.AddScoped(_ => container.GetInstance<IUserAccessor>());
        services.AddScoped(_ => container.GetInstance<IMediator>());
        services.AddScoped(_ => container.GetInstance<IDomainEventDispatcher>());
        services.AddScoped(_ => container.GetInstance<IAuditContext>());

        services.AddIdentity<User, UserRole>().AddEntityFrameworkStores<AppDbContext>();

        RegisterServiceProviderDependencies(services);

        services.BuildServiceProvider(validateScopes: true).UseSimpleInjector(container);
    }

    protected virtual void RegisterServiceProviderDependencies(ServiceCollection services) { }

    protected virtual string GetTestConnectionString() =>
        Configuration.GetConnectionString("Npgsql") ?? throw new PreconditionException("No connection string configured");

    private void RegisterDatabase(IServiceCollection services)
    {
        // Configure Npgsql
        var connectionString = GetTestConnectionString();

        var npgsqlTestStore = new NpgsqlDatabasePerTestStore(connectionString);
        services.AddDbContext<AppDbContext>(b => b.UseNpgsqlDatabasePerTest(npgsqlTestStore).UseProjectables());

        // Register both TestStores
        services.AddSingleton<ITestStore>(new AggregateTestStore(npgsqlTestStore));
    }
}

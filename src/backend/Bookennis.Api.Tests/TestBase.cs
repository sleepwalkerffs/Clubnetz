using System.Diagnostics;
using System.Globalization;
using Bookennis.Api.Data;
using Bookennis.Api.Infrastructure.Tenant;
using Bookennis.Api.Tests.TestUtils;
using Fusonic.Extensions.Mediator;
using Fusonic.Extensions.UnitTests.EntityFrameworkCore;

namespace Bookennis.Api.Tests;

public abstract class TestBase(TestFixture fixture) : TestBase<TestFixture>(fixture);

/// <summary>
/// Tests of handlers that run without a club in the app (the admin panel, registering a club, the profile, signing in with an API key,
/// migrations): no tenant, so the query filter lets every club through like there. The test club is still seeded.
/// </summary>
public abstract class PlatformTestBase : TestBase
{
    protected PlatformTestBase(TestFixture fixture) : base(fixture) => ClearTenantId();
}

public abstract class TestBase<TFixture> : DatabaseUnitTest<AppDbContext, TFixture>
    where TFixture : TestFixture
{
    private readonly ITenantService tenantService;

    protected TestBase(TFixture fixture) : base(fixture)
    {
        CultureInfo.CurrentCulture = CultureInfo.CurrentUICulture = CultureInfo.InvariantCulture;
        tenantService = GetInstance<ITenantService>();
        // The tenant lives as long as the fixture (one per test class): start every test from no tenant, then the test club
        GetInstance<TestTenantService>().Clear();
        var clubId = Query(ctx => ctx.TestData().Club.Id);
        tenantService.SetTenantId(clubId);
    }

    [DebuggerStepThrough]
    protected Task<TResponse> SendAsync<TResponse>(IRequest<TResponse> request)
        => ScopedAsync(() => GetInstance<IMediator>().Send(request));

    protected void SetTenantId(int id) => tenantService.SetTenantId(id);

    /// <summary>No club, like a job or an admin request in the app: the query filter lets every club through.</summary>
    protected void ClearTenantId() => GetInstance<TestTenantService>().Clear();
}
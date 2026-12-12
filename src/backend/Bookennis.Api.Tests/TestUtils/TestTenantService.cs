using Bookennis.Api.Infrastructure.Tenant;

namespace Bookennis.Api.Tests.TestUtils;

/// <summary>
/// The club of a handler test. In the app the tenant comes from the route of the request (<c>MultiTenantServiceMiddleWare</c>); in a test
/// it is set by <see cref="TestBase{TFixture}"/> (the test club, or <c>SetTenantId</c>) and has to reach the handler, which runs in a scope of
/// its own: one instance per fixture, and xUnit gives every test class its own fixture and runs the tests of a class one after the other.
/// So the query filter of the <c>AppDbContext</c> keeps the clubs apart in handler tests like in the app. Jobs and admin handlers run
/// without a club in the app: their tests call <c>ClearTenantId</c>.
/// </summary>
public sealed class TestTenantService : ITenantService
{
    private int? tenantId;

    public bool TryGetTenantId(out int tenantId)
    {
        tenantId = this.tenantId ?? 0;
        return this.tenantId is not null;
    }

    public int? GetTenantId() => tenantId;

    public void SetTenantId(int tenantId) => this.tenantId = tenantId;

    public void Clear() => tenantId = null;
}

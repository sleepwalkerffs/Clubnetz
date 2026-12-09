using Bookennis.Shared.Controller.Admin.Support;

namespace Bookennis.Client.Services.HttpClients.Admin;

/// <summary>The support requests of all clubs, for the platform administrators.</summary>
public interface IAdminSupportHttpClient
{
    public Task<HttpResult<AdminSupportRequestList>> GetRequests(SupportRequestFilter filter, CancellationToken cancellationToken = default);
    public Task<HttpResult<AdminSupportRequestDetail>> GetRequest(int id, CancellationToken cancellationToken = default);
    public Task<HttpResult> MarkDone(int id, CancellationToken cancellationToken = default);
    public Task<HttpResult> Reopen(int id, CancellationToken cancellationToken = default);
}

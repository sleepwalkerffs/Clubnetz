using Bookennis.Shared.Controller.Support;

namespace Bookennis.Client.Services.HttpClients.Support;

public interface ISupportHttpClient
{
    /// <summary>A staff role of the selected club writes to the support of the platform; the answer is the number of the request.</summary>
    public Task<HttpResult<int>> ContactSupport(ContactSupportRequest request, CancellationToken cancellationToken = default);
}

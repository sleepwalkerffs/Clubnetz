using System.Net.Http.Json;
using System.Text.Json;
using Bookennis.Shared.Controller.Support;

namespace Bookennis.Client.Services.HttpClients.Support;

public class SupportHttpClient(HttpClient httpClient, JsonSerializerOptions jsonOptions) : ISupportHttpClient
{
    public async Task<HttpResult<int>> ContactSupport(ContactSupportRequest request, CancellationToken cancellationToken = default)
        => await (await httpClient.PostAsJsonAsync((string?)null, request, jsonOptions, cancellationToken)).AsHttpResult<int>(jsonOptions, cancellationToken);
}

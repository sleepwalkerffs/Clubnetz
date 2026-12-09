using System.Globalization;
using System.Text.Json;
using Bookennis.Shared.Controller.Admin.Support;

namespace Bookennis.Client.Services.HttpClients.Admin;

public class AdminSupportHttpClient(HttpClient httpClient, JsonSerializerOptions jsonOptions) : IAdminSupportHttpClient
{
    public async Task<HttpResult<AdminSupportRequestList>> GetRequests(SupportRequestFilter filter, CancellationToken cancellationToken = default)
        => await (await httpClient.GetAsync($"?filter={filter}", cancellationToken)).AsHttpResult<AdminSupportRequestList>(jsonOptions, cancellationToken);

    public async Task<HttpResult<AdminSupportRequestDetail>> GetRequest(int id, CancellationToken cancellationToken = default)
        => await (await httpClient.GetAsync(id.ToString(CultureInfo.InvariantCulture), cancellationToken)).AsHttpResult<AdminSupportRequestDetail>(jsonOptions, cancellationToken);

    public async Task<HttpResult> MarkDone(int id, CancellationToken cancellationToken = default)
        => await (await httpClient.PostAsync(string.Create(CultureInfo.InvariantCulture, $"{id}/Done"), null, cancellationToken)).AsHttpResult(jsonOptions, cancellationToken);

    public async Task<HttpResult> Reopen(int id, CancellationToken cancellationToken = default)
        => await (await httpClient.PostAsync(string.Create(CultureInfo.InvariantCulture, $"{id}/Reopen"), null, cancellationToken)).AsHttpResult(jsonOptions, cancellationToken);
}

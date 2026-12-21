using System.Text.Json;
using Bookennis.Shared.Controller.Search;

namespace Bookennis.Client.Services.HttpClients.Search;

public class SearchHttpClient(HttpClient httpClient, JsonSerializerOptions jsonOptions) : ISearchHttpClient
{
    public async Task<HttpResult<ClubSearchResult>> Search(string text, CancellationToken cancellationToken = default)
        => await (await httpClient.GetAsync($"?q={Uri.EscapeDataString(text)}", cancellationToken)).AsHttpResult<ClubSearchResult>(jsonOptions, cancellationToken);
}

using Bookennis.Shared.Controller.Search;

namespace Bookennis.Client.Services.HttpClients.Search;

public interface ISearchHttpClient
{
    Task<HttpResult<ClubSearchResult>> Search(string text, CancellationToken cancellationToken = default);
}

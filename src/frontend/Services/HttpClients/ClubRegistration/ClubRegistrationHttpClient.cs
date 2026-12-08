using System.Net.Http.Json;
using System.Text.Json;
using Bookennis.Shared.Controller.ClubRegistration;

namespace Bookennis.Client.Services.HttpClients.ClubRegistration;

public class ClubRegistrationHttpClient(HttpClient httpClient, JsonSerializerOptions jsonOptions) : IClubRegistrationHttpClient
{
    public async Task<HttpResult<int>> RegisterClub(RegisterClubRequest request, CancellationToken cancellationToken = default)
        => await (await httpClient.PostAsJsonAsync((string?)null, request, jsonOptions, cancellationToken)).AsHttpResult<int>(jsonOptions, cancellationToken);
}

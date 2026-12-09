using Bookennis.Client.Services.HttpClients;
using Bookennis.Client.Services.HttpClients.ClubRegistration;
using Bookennis.Client.Services.Store.Base;
using Bookennis.Shared.Controller.ClubRegistration;

namespace Bookennis.Client.Services.Store.ClubRegistration;

public sealed class ClubRegistrationStore(IClubRegistrationHttpClient httpClient) : SemaphoreStore, IClubRegistrationStore
{
    public async Task<HttpResult<int>> RegisterClub(RegisterClubRequest request)
        => (HttpResult<int>)await RunInSavingContextAsync(async cancellationToken => await httpClient.RegisterClub(request, cancellationToken), nameof(RegisterClub));
}

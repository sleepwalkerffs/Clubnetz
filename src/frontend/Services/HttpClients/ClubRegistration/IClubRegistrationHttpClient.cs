using Bookennis.Shared.Controller.ClubRegistration;

namespace Bookennis.Client.Services.HttpClients.ClubRegistration;

public interface IClubRegistrationHttpClient
{
    /// <summary>Registers a new club with the caller as its admin; returns the id of the club.</summary>
    public Task<HttpResult<int>> RegisterClub(RegisterClubRequest request, CancellationToken cancellationToken = default);
}

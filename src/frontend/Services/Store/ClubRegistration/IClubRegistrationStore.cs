using Bookennis.Client.Services.HttpClients;
using Bookennis.Client.Services.Store.Base;
using Bookennis.Shared.Controller.ClubRegistration;

namespace Bookennis.Client.Services.Store.ClubRegistration;

/// <summary>A signed-in user registers a new club (page <c>/register-club</c>).</summary>
public interface IClubRegistrationStore : ISemaphoreStore
{
    /// <summary>Creates the club with the caller as its admin; the result is the id of the new club.</summary>
    Task<HttpResult<int>> RegisterClub(RegisterClubRequest request);
}

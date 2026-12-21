using Bookennis.Shared.Controller.Club;
using Bookennis.Shared.Controller.ClubProfile;

namespace Bookennis.Client.Services.HttpClients.ClubProfile;

public interface IClubProfileHttpClient
{
    Task<HttpResult<GetClubProfileResult>> GetClubProfile(int clubId, CancellationToken cancellationToken = default);

    Task<HttpResult<GetBookingOptionsResult>> GetBookingOptions(CancellationToken cancellationToken = default);

    Task<HttpResult> UpdatePinnedCards(UpdatePinnedCardsModel model, CancellationToken cancellationToken = default);

    Task<HttpResult<UploadClubLogoResult>> UploadLogo(int clubId, Stream imageStream, string fileName, string contentType, CancellationToken cancellationToken = default);

    Task<HttpResult> DeleteLogo(int clubId, CancellationToken cancellationToken = default);
}

using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Bookennis.Shared.Controller.Club;
using Bookennis.Shared.Controller.ClubProfile;
using Microsoft.AspNetCore.Components;

namespace Bookennis.Client.Services.HttpClients.ClubProfile;

public class ClubProfileHttpClient(HttpClient httpClient, IServiceProvider serviceProvider, JsonSerializerOptions jsonOptions) : IClubProfileHttpClient
{
    public async Task<HttpResult<GetClubProfileResult>> GetClubProfile(int clubId, CancellationToken cancellationToken)
    {
        var apiUrl = serviceProvider.GetRequiredService<NavigationManager>().BaseApiUrl();
        //var apiUrl = configuration["ApiUrl"];
        return await (await httpClient.GetAsync(apiUrl! + $"Clubs/{clubId}/ClubProfile", cancellationToken)).AsHttpResult<GetClubProfileResult>(jsonOptions, cancellationToken);
    }

    public async Task<HttpResult<GetBookingOptionsResult>> GetBookingOptions(CancellationToken cancellationToken)
        => await (await httpClient.GetAsync("BookingOptions", cancellationToken)).AsHttpResult<GetBookingOptionsResult>(jsonOptions, cancellationToken);

    public async Task<HttpResult> UpdatePinnedCards(UpdatePinnedCardsModel model, CancellationToken cancellationToken)
        => await (await httpClient.PutAsJsonAsync("PinnedCards", model, jsonOptions, cancellationToken)).AsHttpResult(jsonOptions, cancellationToken);

    public async Task<HttpResult<UploadClubLogoResult>> UploadLogo(int clubId, Stream imageStream, string fileName, string contentType, CancellationToken cancellationToken)
    {
        using var content = new MultipartFormDataContent();
        var streamContent = new StreamContent(imageStream);
        streamContent.Headers.ContentType = new MediaTypeHeaderValue(contentType);
        content.Add(streamContent, "file", fileName);
        return await (await httpClient.PostAsync(LogoUrl(clubId), content, cancellationToken)).AsHttpResult<UploadClubLogoResult>(jsonOptions, cancellationToken);
    }

    public async Task<HttpResult> DeleteLogo(int clubId, CancellationToken cancellationToken)
        => await (await httpClient.DeleteAsync(LogoUrl(clubId), cancellationToken)).AsHttpResult(jsonOptions, cancellationToken);

    /// <summary>The logo belongs to the club, not to its profile: outside the base address of this client.</summary>
    private string LogoUrl(int clubId) => serviceProvider.GetRequiredService<NavigationManager>().BaseApiUrl() + $"Clubs/{clubId}/Logo";
}
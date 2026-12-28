using System.Globalization;
using System.Net.Http.Json;
using System.Text.Json;
using Bookennis.Shared.Controller.WhatsNew;

namespace Bookennis.Client.Services.HttpClients.WhatsNew;

/// <summary>"What's new" of the signed-in user (<c>api/WhatsNew</c>).</summary>
public interface IWhatsNewHttpClient
{
    public Task<HttpResult<WhatsNewResult>> Get(CancellationToken cancellationToken = default);
    /// <param name="until">The newest release on the screen: what was published after it stays new.</param>
    public Task<HttpResult> MarkSeen(DateTimeOffset? until, CancellationToken cancellationToken = default);
}

public class WhatsNewHttpClient(HttpClient httpClient, JsonSerializerOptions jsonOptions) : IWhatsNewHttpClient
{
    public async Task<HttpResult<WhatsNewResult>> Get(CancellationToken cancellationToken = default)
        => await (await httpClient.GetAsync("WhatsNew", cancellationToken)).AsHttpResult<WhatsNewResult>(jsonOptions, cancellationToken);

    public async Task<HttpResult> MarkSeen(DateTimeOffset? until, CancellationToken cancellationToken = default)
    {
        var url = until is { } shown ? $"WhatsNew/Seen?until={Uri.EscapeDataString(shown.ToString("O", CultureInfo.InvariantCulture))}" : "WhatsNew/Seen";
        return await (await httpClient.PostAsync(url, null, cancellationToken)).AsHttpResult(jsonOptions, cancellationToken);
    }
}

/// <summary>The release notes in the admin panel (<c>api/Admin/Releases</c>).</summary>
public interface IAdminReleasesHttpClient
{
    public Task<HttpResult<AdminReleaseList>> GetReleases(CancellationToken cancellationToken = default);
    public Task<HttpResult> UpdateEntry(int releaseId, int entryId, UpdateReleaseEntryModel model, CancellationToken cancellationToken = default);
    public Task<HttpResult> Publish(int releaseId, PublishReleaseModel model, CancellationToken cancellationToken = default);
    public Task<HttpResult> Unpublish(int releaseId, CancellationToken cancellationToken = default);
    public Task<HttpResult> SendTestEmail(int releaseId, CancellationToken cancellationToken = default);
}

public class AdminReleasesHttpClient(HttpClient httpClient, JsonSerializerOptions jsonOptions) : IAdminReleasesHttpClient
{
    public async Task<HttpResult<AdminReleaseList>> GetReleases(CancellationToken cancellationToken = default)
        => await (await httpClient.GetAsync(string.Empty, cancellationToken)).AsHttpResult<AdminReleaseList>(jsonOptions, cancellationToken);

    public async Task<HttpResult> UpdateEntry(int releaseId, int entryId, UpdateReleaseEntryModel model, CancellationToken cancellationToken = default)
        => await (await httpClient.PutAsJsonAsync(string.Create(CultureInfo.InvariantCulture, $"{releaseId}/Entries/{entryId}"), model, jsonOptions, cancellationToken)).AsHttpResult(jsonOptions, cancellationToken);

    public async Task<HttpResult> Publish(int releaseId, PublishReleaseModel model, CancellationToken cancellationToken = default)
        => await (await httpClient.PostAsJsonAsync(string.Create(CultureInfo.InvariantCulture, $"{releaseId}/Publish"), model, jsonOptions, cancellationToken)).AsHttpResult(jsonOptions, cancellationToken);

    public async Task<HttpResult> Unpublish(int releaseId, CancellationToken cancellationToken = default)
        => await (await httpClient.PostAsync(string.Create(CultureInfo.InvariantCulture, $"{releaseId}/Unpublish"), null, cancellationToken)).AsHttpResult(jsonOptions, cancellationToken);

    public async Task<HttpResult> SendTestEmail(int releaseId, CancellationToken cancellationToken = default)
        => await (await httpClient.PostAsync(string.Create(CultureInfo.InvariantCulture, $"{releaseId}/TestEmail"), null, cancellationToken)).AsHttpResult(jsonOptions, cancellationToken);
}

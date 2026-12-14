using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Bookennis.Shared.Controller.Members;

namespace Bookennis.Client.Services.HttpClients.MemberImport;

public class MemberImportHttpClient(HttpClient httpClient, JsonSerializerOptions jsonOptions) : IMemberImportHttpClient
{
    public async Task<HttpResult<ReadMemberImportFileResult>> ReadFile(Stream content, string fileName, CancellationToken cancellationToken = default)
    {
        using var form = new MultipartFormDataContent();
        var streamContent = new StreamContent(content);
        streamContent.Headers.ContentType = new MediaTypeHeaderValue("application/octet-stream");
        form.Add(streamContent, "file", fileName);
        return await (await httpClient.PostAsync("file", form, cancellationToken)).AsHttpResult<ReadMemberImportFileResult>(jsonOptions, cancellationToken);
    }

    public async Task<HttpResult<MemberImportPreviewResult>> Preview(MemberImportRequest request, CancellationToken cancellationToken = default)
        => await (await httpClient.PostAsJsonAsync("preview", request, jsonOptions, cancellationToken)).AsHttpResult<MemberImportPreviewResult>(jsonOptions, cancellationToken);

    public async Task<HttpResult<ImportMembersResult>> Import(MemberImportRequest request, CancellationToken cancellationToken = default)
        => await (await httpClient.PostAsJsonAsync("", request, jsonOptions, cancellationToken)).AsHttpResult<ImportMembersResult>(jsonOptions, cancellationToken);

    public async Task<HttpResult<MemberInvitationStatus>> GetInvitationStatus(CancellationToken cancellationToken = default)
        => await (await httpClient.GetAsync("invitations", cancellationToken)).AsHttpResult<MemberInvitationStatus>(jsonOptions, cancellationToken);

    public async Task<HttpResult<SendMemberInvitationsResult>> SendInvitations(SendMemberInvitationsRequest request, CancellationToken cancellationToken = default)
        => await (await httpClient.PostAsJsonAsync("invitations", request, jsonOptions, cancellationToken)).AsHttpResult<SendMemberInvitationsResult>(jsonOptions, cancellationToken);
}

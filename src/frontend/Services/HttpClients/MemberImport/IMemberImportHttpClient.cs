using Bookennis.Shared.Controller.Members;

namespace Bookennis.Client.Services.HttpClients.MemberImport;

public interface IMemberImportHttpClient
{
    public Task<HttpResult<ReadMemberImportFileResult>> ReadFile(Stream content, string fileName, CancellationToken cancellationToken = default);
    public Task<HttpResult<MemberImportPreviewResult>> Preview(MemberImportRequest request, CancellationToken cancellationToken = default);
    public Task<HttpResult<ImportMembersResult>> Import(MemberImportRequest request, CancellationToken cancellationToken = default);
    public Task<HttpResult<MemberInvitationStatus>> GetInvitationStatus(CancellationToken cancellationToken = default);
    public Task<HttpResult<SendMemberInvitationsResult>> SendInvitations(SendMemberInvitationsRequest request, CancellationToken cancellationToken = default);
}

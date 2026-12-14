using Bookennis.Client.Services.HttpClients;
using Bookennis.Client.Services.HttpClients.MemberImport;
using Bookennis.Client.Services.Store.Base;
using Bookennis.Shared.Controller.Members;

namespace Bookennis.Client.Services.Store.MemberImport;

public class MemberImportStore(IMemberImportHttpClient httpClient) : SemaphoreStore, IMemberImportStore
{
    public event Action? OnInvitationStatusChanged;

    public MemberInvitationStatus? InvitationStatus { get; private set; }

    public async Task<HttpResult<ReadMemberImportFileResult>> ReadFile(Stream content, string fileName)
    {
        HttpResult<ReadMemberImportFileResult> result = null!;
        await RunInSavingContextAsync(async cancellationToken => result = await httpClient.ReadFile(content, fileName, cancellationToken), nameof(ReadFile));
        return result;
    }

    public async Task<HttpResult<MemberImportPreviewResult>> Preview(MemberImportRequest request)
    {
        HttpResult<MemberImportPreviewResult> result = null!;
        await RunInLoadingContextAsync(async cancellationToken => result = await httpClient.Preview(request, cancellationToken), nameof(Preview));
        return result;
    }

    public async Task<HttpResult<ImportMembersResult>> Import(MemberImportRequest request)
    {
        HttpResult<ImportMembersResult> result = null!;
        await RunInSavingContextAsync(async cancellationToken => result = await httpClient.Import(request, cancellationToken), nameof(Import));
        return result;
    }

    public Task LoadInvitationStatus() => RunInLoadingContextAsync(async cancellationToken =>
    {
        var response = await httpClient.GetInvitationStatus(cancellationToken);
        if (response is { Success: true, Dto: not null })
        {
            InvitationStatus = response.Dto;
            OnInvitationStatusChanged?.Invoke();
        }
    }, nameof(LoadInvitationStatus));

    public async Task<HttpResult<SendMemberInvitationsResult>> SendInvitations(bool includeInvited)
    {
        HttpResult<SendMemberInvitationsResult> result = null!;
        await RunInSavingContextAsync(async cancellationToken => result = await httpClient.SendInvitations(new SendMemberInvitationsRequest(includeInvited), cancellationToken), nameof(SendInvitations));
        return result;
    }
}

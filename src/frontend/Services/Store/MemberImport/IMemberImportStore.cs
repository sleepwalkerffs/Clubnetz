using Bookennis.Client.Services.HttpClients;
using Bookennis.Client.Services.Store.Base;
using Bookennis.Shared.Controller.Members;

namespace Bookennis.Client.Services.Store.MemberImport;

/// <summary>Importing members from an Excel or CSV file and inviting them (Member management, admins).</summary>
public interface IMemberImportStore : ISemaphoreStore
{
    event Action? OnInvitationStatusChanged;

    /// <summary>How many imported people can't use the club yet; <c>null</c> until loaded.</summary>
    MemberInvitationStatus? InvitationStatus { get; }

    Task<HttpResult<ReadMemberImportFileResult>> ReadFile(Stream content, string fileName);
    Task<HttpResult<MemberImportPreviewResult>> Preview(MemberImportRequest request);
    Task<HttpResult<ImportMembersResult>> Import(MemberImportRequest request);
    Task LoadInvitationStatus();
    Task<HttpResult<SendMemberInvitationsResult>> SendInvitations(bool includeInvited);
}

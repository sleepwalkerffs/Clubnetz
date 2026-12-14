using Bookennis.Api.Business.Billing;
using Bookennis.Api.Business.Demo;
using Bookennis.Api.Business.Members.Import;
using Bookennis.Api.Infrastructure.Authorization;
using Bookennis.Domain.Billing;
using Bookennis.Shared.Controller.Members;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Bookennis.Api.Controllers.Members;

/// <summary>
/// Importing members from another system (an Excel or CSV export) and inviting them to set their password. Member management;
/// signed-in admins only, never with a club API key: an import creates accounts.
/// </summary>
[RequiresModule(ClubModule.MemberManagement)]
[Authorize(AuthorizationPolicies.MemberImporter)]
public class MemberImportController(IMediator mediator) : ClubControllerBase
{
    /// <summary>The sheets of the file, every cell as text, to map the columns. Nothing is stored.</summary>
    [HttpPost("file")]
    [RequestSizeLimit(ReadMemberImportFile.MaxFileSize + 64 * 1024)]
    public async Task<ReadMemberImportFileResult> ReadFile(IFormFile file, CancellationToken cancellationToken)
    {
        if (file.Length > ReadMemberImportFile.MaxFileSize)
            throw new Domain.Exceptions.PreconditionException(Domain.Members.Import.MemberImportErrorCode.MemberImportFileTooLarge, "The file is too large.");

        using var stream = new MemoryStream();
        await file.CopyToAsync(stream, cancellationToken);
        return await mediator.Send(new ReadMemberImportFile(file.FileName, stream.ToArray()), cancellationToken);
    }

    [HttpPost("preview")]
    public Task<MemberImportPreviewResult> Preview([FromRoute] int clubId, MemberImportRequest request, CancellationToken cancellationToken)
        => mediator.Send(new PreviewMemberImport(clubId, request), cancellationToken);

    [HttpPost]
    [DisabledInDemo]
    public Task<ImportMembersResult> Import([FromRoute] int clubId, MemberImportRequest request, CancellationToken cancellationToken)
        => mediator.Send(new ImportMembers(clubId, request), cancellationToken);

    [HttpGet("invitations")]
    public Task<MemberInvitationStatus> GetInvitationStatus([FromRoute] int clubId, CancellationToken cancellationToken)
        => mediator.Send(new GetMemberInvitationStatus(clubId, DateTimeOffset.UtcNow), cancellationToken);

    [HttpPost("invitations")]
    [DisabledInDemo]
    public Task<SendMemberInvitationsResult> SendInvitations([FromRoute] int clubId, SendMemberInvitationsRequest request, CancellationToken cancellationToken)
        => mediator.Send(new SendMemberInvitations(clubId, request.Reminders, DateTimeOffset.UtcNow), cancellationToken);
}

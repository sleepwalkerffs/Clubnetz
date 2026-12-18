using Bookennis.Api.Data;
using Bookennis.Shared.Controller.Members;

namespace Bookennis.Api.Business.Members.Import;

/// <summary>What <see cref="ImportMembers"/> would do with every row, without changing anything.</summary>
public record PreviewMemberImport(int ClubId, MemberImportRequest Request) : IQuery<MemberImportPreviewResult>
{
    public class Handler(AppDbContext context) : IRequestHandler<PreviewMemberImport, MemberImportPreviewResult>
    {
        public async Task<MemberImportPreviewResult> Handle(PreviewMemberImport request, CancellationToken cancellationToken)
            => (await MemberImportPlanning.Load(context, request.ClubId, request.Request.Rows, request.Request.DefaultGender, cancellationToken)).ToPreview();
    }
}

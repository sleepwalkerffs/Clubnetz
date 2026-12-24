using Bookennis.Api.Business.Accounting;
using Bookennis.Api.Business.Billing;
using Bookennis.Api.Business.Demo;
using Bookennis.Api.Infrastructure.Authorization;
using Bookennis.Api.Infrastructure.Configuration;
using Bookennis.Api.Infrastructure.User;
using Bookennis.Domain.Billing;
using Bookennis.Shared.Controller.Accounting;
using Fusonic.Extensions.Common.Security;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace Bookennis.Api.Controllers.Accounting;

/// <summary>
/// The receipts a member sends to the treasurer, only their own ones. Signed-in users with the permission only, never with an API key. The
/// treasurer decides about them in <see cref="AccountingController"/>.
/// </summary>
[RequiresModule(ClubModule.Accounting)]
[Authorize(AuthorizationPolicies.ExpenseClaimMember)]
public class ExpenseClaimsController(IMediator mediator, IUserAccessor userAccessor) : ClubControllerBase
{
    /// <summary>5 files of 10 MB and the fields around them.</summary>
    private const long MaxRequestSize = 52 * 1024 * 1024;

    [HttpGet]
    public Task<MyExpenseClaimsDto> GetMyExpenseClaims(int clubId, CancellationToken cancellationToken)
        => mediator.Send(new GetMyExpenseClaims(clubId, userAccessor.GetUserId()), cancellationToken);

    // Who is no active member any more still sees what happens with the old ones and can take them back, but sends or changes none
    [DisabledInDemo]
    [HttpPost]
    [Authorize(AuthorizationPolicies.ExpenseClaimSender)]
    [EnableRateLimiting(RateLimitingConfiguration.ExpenseClaimPolicy)]
    [RequestSizeLimit(MaxRequestSize)]
    public Task<ExpenseClaimDto> CreateExpenseClaim(int clubId, [FromForm] SaveExpenseClaimModel model, [FromForm] List<IFormFile> files, CancellationToken cancellationToken)
        => mediator.Send(new CreateExpenseClaim(clubId, userAccessor.GetUserId(), model, files, DateTimeOffset.UtcNow), cancellationToken);

    /// <summary>Changes a receipt that is not decided yet and sends it again (also the answer to a question).</summary>
    [DisabledInDemo]
    [HttpPut("{expenseClaimId:int}")]
    [Authorize(AuthorizationPolicies.ExpenseClaimSender)]
    [EnableRateLimiting(RateLimitingConfiguration.ExpenseClaimPolicy)]
    [RequestSizeLimit(MaxRequestSize)]
    public Task<ExpenseClaimDto> UpdateExpenseClaim(int clubId, int expenseClaimId, [FromForm] SaveExpenseClaimModel model, [FromForm] List<IFormFile> files, CancellationToken cancellationToken)
        => mediator.Send(new UpdateExpenseClaim(clubId, userAccessor.GetUserId(), expenseClaimId, model, files, DateTimeOffset.UtcNow), cancellationToken);

    [DisabledInDemo]
    [HttpDelete("{expenseClaimId:int}")]
    public Task DeleteExpenseClaim(int clubId, int expenseClaimId, CancellationToken cancellationToken)
        => mediator.Send(new DeleteExpenseClaim(clubId, userAccessor.GetUserId(), expenseClaimId), cancellationToken);

    // Always served as a download (never inline): the files are uploaded by people
    [HttpGet("{expenseClaimId:int}/files/{receiptId:int}")]
    public async Task<IActionResult> GetMyExpenseClaimFile(int clubId, int expenseClaimId, int receiptId, CancellationToken cancellationToken)
    {
        var result = await mediator.Send(new GetMyExpenseClaimFile(clubId, userAccessor.GetUserId(), expenseClaimId, receiptId), cancellationToken);
        Response.Headers.XContentTypeOptions = "nosniff";
        return File(result.Data, result.ContentType, result.FileName);
    }
}

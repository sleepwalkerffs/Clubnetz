using Bookennis.Api.Business.ClubEvents;
using Bookennis.Api.Data;
using Bookennis.Domain.Accounting;
using Bookennis.Domain.Exceptions;
using Bookennis.Shared.Controller.Accounting;
using Fusonic.Extensions.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;

namespace Bookennis.Api.Business.Accounting;

/// <summary>The receipts that wait for an entry, newest first.</summary>
public record GetAccountingReceiptInbox(int ClubId) : IQuery<List<AccountingReceiptDto>>
{
    public class Handler(AppDbContext context) : IRequestHandler<GetAccountingReceiptInbox, List<AccountingReceiptDto>>
    {
        public async Task<List<AccountingReceiptDto>> Handle(GetAccountingReceiptInbox request, CancellationToken cancellationToken)
        {
            var receipts = await context.AccountingReceipts.AsNoTracking()
                .Where(r => r.ClubId == request.ClubId).InInbox(context)
                .OrderByDescending(r => r.UploadedAt).ThenByDescending(r => r.Id)
                .ToListAsync(cancellationToken);
            var names = await context.MemberNames(request.ClubId, receipts.Select(r => r.UploadedByMemberId), cancellationToken);
            return receipts.Select(r => r.ToDto(null, names)).ToList();
        }
    }
}

/// <summary>Uploads a receipt into the inbox (a photo from the phone or a PDF). It is attached to an entry when the entry is saved.</summary>
public record UploadAccountingReceipt(int ClubId, int UserId, IFormFile File, DateTimeOffset Now) : ICommand<AccountingReceiptDto>
{
    public class Handler(AppDbContext context) : IRequestHandler<UploadAccountingReceipt, AccountingReceiptDto>
    {
        public async Task<AccountingReceiptDto> Handle(UploadAccountingReceipt request, CancellationToken cancellationToken)
        {
            await context.GetAccountingSettings(request.ClubId, cancellationToken);

            // Checked before reading, so that an oversized upload is not loaded into memory
            if (request.File.Length > AccountingReceipt.MaxSizeInBytes)
                throw new PreconditionException(AccountingErrorCode.AccountingReceiptTooLarge, [(AccountingReceipt.MaxSizeInBytes / (1024 * 1024)).ToString()], "The file is too large.");

            await using var input = request.File.OpenReadStream();
            using var buffer = new MemoryStream();
            await input.CopyToAsync(buffer, cancellationToken);

            var memberId = await context.GetClubMemberId(request.UserId, request.ClubId, cancellationToken);
            var receipt = new AccountingReceipt(request.ClubId, request.File.FileName, buffer.ToArray(), memberId, request.Now);
            context.Add(receipt);
            await context.SaveChangesAsync(cancellationToken);

            return receipt.ToDto(null, await context.MemberNames(request.ClubId, [memberId], cancellationToken));
        }
    }
}

/// <summary>Deletes a receipt from the inbox. A receipt of an entry is taken off the entry first (in an open year).</summary>
public record DeleteAccountingReceipt(int ClubId, int ReceiptId) : ICommand
{
    public class Handler(AppDbContext context) : IRequestHandler<DeleteAccountingReceipt>
    {
        public async Task<Unit> Handle(DeleteAccountingReceipt request, CancellationToken cancellationToken)
        {
            await context.LockAccounting(request.ClubId, cancellationToken);
            var receipt = await context.AccountingReceipts.SingleRequiredAsync(r => r.Id == request.ReceiptId && r.ClubId == request.ClubId, cancellationToken);
            if (receipt.EntryId is { } entryId)
            {
                var number = await context.AccountingEntries.Where(e => e.Id == entryId).Select(e => e.Number).FirstAsync(cancellationToken);
                throw new PreconditionException(AccountingErrorCode.AccountingReceiptAlreadyBooked, [number.ToString(System.Globalization.CultureInfo.InvariantCulture)], "The receipt belongs to an entry.");
            }

            if (!await context.AccountingReceipts.Where(r => r.Id == receipt.Id).InInbox(context).AnyAsync(cancellationToken))
                throw new PreconditionException(AccountingErrorCode.AccountingReceiptOfExpenseClaim, "A member sent the receipt: decide about it there.");

            context.AccountingReceipts.Remove(receipt);
            await context.SaveChangesAsync(cancellationToken);
            return default;
        }
    }
}

/// <summary>
/// The file of a receipt. Served as a download with the content type of its extension, never the one the browser sent. A file a member sent
/// that waits with its receipt is for the treasurer (<paramref name="IsManager"/>): an auditor sees it once it is booked.
/// </summary>
public record GetAccountingReceiptFile(int ClubId, int ReceiptId, bool IsManager) : IQuery<AccountingReceiptFile>
{
    public class Handler(AppDbContext context) : IRequestHandler<GetAccountingReceiptFile, AccountingReceiptFile>
    {
        public async Task<AccountingReceiptFile> Handle(GetAccountingReceiptFile request, CancellationToken cancellationToken)
        {
            var receipts = context.AccountingReceipts.AsNoTracking().Where(r => r.Id == request.ReceiptId && r.ClubId == request.ClubId);
            if (!request.IsManager)
                receipts = receipts.Where(r => r.EntryId != null || r.ExpenseClaimId == null
                                               || context.ExpenseClaims.Any(c => c.Id == r.ExpenseClaimId && c.Status == Domain.Accounting.ExpenseClaimStatus.Booked));
            var receipt = await receipts.Include(r => r.Content).SingleRequiredAsync(cancellationToken);
            return new AccountingReceiptFile(receipt.Content.Data, receipt.ContentType, receipt.FileName);
        }
    }
}

internal static class AccountingReceiptQueries
{
    /// <summary>Without an entry, and not of a receipt a member sent that is still open (those wait with their claim).</summary>
    public static IQueryable<AccountingReceipt> InInbox(this IQueryable<AccountingReceipt> receipts, AppDbContext context)
        => receipts.Where(r => r.EntryId == null
                               && (r.ExpenseClaimId == null || context.ExpenseClaims.Any(c => c.Id == r.ExpenseClaimId && c.Status == Domain.Accounting.ExpenseClaimStatus.Booked)));
}

public record AccountingReceiptFile(byte[] Data, string ContentType, string FileName);

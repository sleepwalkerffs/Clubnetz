using System.Globalization;
using Bookennis.Api.Business.ClubEvents;
using Bookennis.Api.Data;
using Bookennis.Domain.Accounting;
using Bookennis.Domain.Exceptions;
using Bookennis.Domain.Members;
using Bookennis.Shared.Controller.Accounting;
using Fusonic.Extensions.Common.Entities;
using Fusonic.Extensions.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;
using ExpenseClaimStatus = Bookennis.Domain.Accounting.ExpenseClaimStatus;
using ExpensePaidBy = Bookennis.Domain.Accounting.ExpensePaidBy;

namespace Bookennis.Api.Business.Accounting;

// ---------- for the member ----------

/// <summary>The receipts the member sent to the treasurer, newest first. Never those of others.</summary>
public record GetMyExpenseClaims(int ClubId, int UserId) : IQuery<MyExpenseClaimsDto>
{
    public class Handler(AppDbContext context) : IRequestHandler<GetMyExpenseClaims, MyExpenseClaimsDto>
    {
        public async Task<MyExpenseClaimsDto> Handle(GetMyExpenseClaims request, CancellationToken cancellationToken)
        {
            var region = await context.GetAccountingRegion(request.ClubId, cancellationToken);
            var memberId = await context.GetClubMemberId(request.UserId, request.ClubId, cancellationToken);
            var claims = memberId is null
                ? []
                : await context.ExpenseClaims.AsNoTracking()
                    .Where(c => c.ClubId == request.ClubId && c.MemberId == memberId)
                    .OrderByDescending(c => c.SubmittedAt).ThenByDescending(c => c.Id)
                    .Take(200)
                    .ToListAsync(cancellationToken);

            return new MyExpenseClaimsDto
            {
                IsAvailable = await context.AccountingSettings.AnyAsync(s => s.ClubId == request.ClubId, cancellationToken),
                Country = (global::Bookennis.Shared.Controller.Shared.Country)region.Country,
                Currency = region.Currency,
                Claims = await ExpenseClaimMapper.ToDtos(context, request.ClubId, claims, forTreasurer: false, cancellationToken),
            };
        }
    }
}

/// <summary>A member sends a receipt: what they bought for the club (they get the money back) or an invoice the club has to pay.</summary>
public record CreateExpenseClaim(int ClubId, int UserId, SaveExpenseClaimModel Model, IReadOnlyList<IFormFile> Files, DateTimeOffset Now) : ICommand<ExpenseClaimDto>
{
    public class Handler(AppDbContext context, IExpenseClaimPushNotifier notifier) : IRequestHandler<CreateExpenseClaim, ExpenseClaimDto>
    {
        public async Task<ExpenseClaimDto> Handle(CreateExpenseClaim request, CancellationToken cancellationToken)
        {
            await context.GetAccountingSettings(request.ClubId, cancellationToken);
            ExpenseClaimFiles.EnsureValid(request.Files, 0);
            await context.LockAccounting(request.ClubId, cancellationToken);

            var member = await ExpenseClaimMapper.Member(context, request.ClubId, request.UserId, cancellationToken);
            if (await context.ExpenseClaims.CountAsync(c => c.ClubId == request.ClubId && c.MemberId == member.Id
                    && (c.Status == ExpenseClaimStatus.Submitted || c.Status == ExpenseClaimStatus.Question), cancellationToken) >= ExpenseClaim.MaxOpenPerMember)
                throw new PreconditionException(AccountingErrorCode.AccountingExpenseClaimTooMany, [ExpenseClaim.MaxOpenPerMember.ToString(CultureInfo.InvariantCulture)], "Too many open receipts.");

            // Counted and measured by the sizes the request declares: nothing is read into memory before that passed
            await ExpenseClaimFiles.EnsureSpace(context, request.ClubId, member.Id, request.Files, [], cancellationToken);
            var files = await ExpenseClaimFiles.Read(request.Files, cancellationToken);
            var claim = new ExpenseClaim(request.ClubId, member.Id, member.Name, await ExpenseClaimMapper.ToData(context, request.ClubId, request.Model, cancellationToken), request.Now);
            context.Add(claim);
            await context.SaveChangesAsync(cancellationToken);
            ExpenseClaimFiles.Add(context, claim, files, member.Id, request.Now);
            await context.SaveChangesAsync(cancellationToken);

            await notifier.ClaimSent(claim.Id, request.UserId, cancellationToken);
            return await ExpenseClaimMapper.ToDto(context, claim, forTreasurer: false, cancellationToken);
        }
    }
}

/// <summary>The member changes a receipt that is not decided yet and sends it again: the answer to a question of the treasurer, too.</summary>
public record UpdateExpenseClaim(int ClubId, int UserId, int ExpenseClaimId, SaveExpenseClaimModel Model, IReadOnlyList<IFormFile> Files, DateTimeOffset Now) : ICommand<ExpenseClaimDto>
{
    public class Handler(AppDbContext context, IExpenseClaimPushNotifier notifier) : IRequestHandler<UpdateExpenseClaim, ExpenseClaimDto>
    {
        public async Task<ExpenseClaimDto> Handle(UpdateExpenseClaim request, CancellationToken cancellationToken)
        {
            var keptIds = request.Model.KeptFileIds.Distinct().ToList();
            ExpenseClaimFiles.EnsureValid(request.Files, keptIds.Count);
            await context.LockAccounting(request.ClubId, cancellationToken);

            var member = await ExpenseClaimMapper.Member(context, request.ClubId, request.UserId, cancellationToken);
            var claim = await context.ExpenseClaims.SingleRequiredAsync(c => c.Id == request.ExpenseClaimId && c.ClubId == request.ClubId && c.MemberId == member.Id, cancellationToken);
            claim.Resubmit(await ExpenseClaimMapper.ToData(context, request.ClubId, request.Model, cancellationToken), request.Now);

            // A file that belongs to an entry is not the member's any more
            var existing = await context.AccountingReceipts.Where(r => r.ClubId == request.ClubId && r.ExpenseClaimId == claim.Id && r.EntryId == null).ToListAsync(cancellationToken);
            if (keptIds.Any(id => existing.All(r => r.Id != id)))
                throw new EntityNotFoundException(typeof(AccountingReceipt));
            var removed = existing.Where(r => !keptIds.Contains(r.Id)).ToList();
            await ExpenseClaimFiles.EnsureSpace(context, request.ClubId, member.Id, request.Files, removed.ConvertAll(r => r.Id), cancellationToken);
            var files = await ExpenseClaimFiles.Read(request.Files, cancellationToken);
            context.AccountingReceipts.RemoveRange(removed);
            ExpenseClaimFiles.Add(context, claim, files, member.Id, request.Now);
            await context.SaveChangesAsync(cancellationToken);

            await notifier.ClaimSent(claim.Id, request.UserId, cancellationToken);
            return await ExpenseClaimMapper.ToDto(context, claim, forTreasurer: false, cancellationToken);
        }
    }
}

/// <summary>The member takes back a receipt that is not decided yet, or deletes a rejected one: it is deleted with its files.</summary>
public record DeleteExpenseClaim(int ClubId, int UserId, int ExpenseClaimId) : ICommand
{
    public class Handler(AppDbContext context) : IRequestHandler<DeleteExpenseClaim>
    {
        public async Task<Unit> Handle(DeleteExpenseClaim request, CancellationToken cancellationToken)
        {
            await context.LockAccounting(request.ClubId, cancellationToken);
            var member = await ExpenseClaimMapper.Member(context, request.ClubId, request.UserId, cancellationToken);
            var claim = await context.ExpenseClaims.SingleRequiredAsync(c => c.Id == request.ExpenseClaimId && c.ClubId == request.ClubId && c.MemberId == member.Id, cancellationToken);
            claim.EnsureDeletableByMember();
            await ExpenseClaimFiles.RemoveClaims(context, [claim], cancellationToken);
            await context.SaveChangesAsync(cancellationToken);
            return default;
        }
    }
}

/// <summary>A file the member sent, only for themselves.</summary>
public record GetMyExpenseClaimFile(int ClubId, int UserId, int ExpenseClaimId, int ReceiptId) : IQuery<AccountingReceiptFile>
{
    public class Handler(AppDbContext context) : IRequestHandler<GetMyExpenseClaimFile, AccountingReceiptFile>
    {
        public async Task<AccountingReceiptFile> Handle(GetMyExpenseClaimFile request, CancellationToken cancellationToken)
        {
            var member = await ExpenseClaimMapper.Member(context, request.ClubId, request.UserId, cancellationToken);
            var receipt = await context.AccountingReceipts.AsNoTracking().Include(r => r.Content)
                .SingleRequiredAsync(r => r.Id == request.ReceiptId && r.ClubId == request.ClubId && r.ExpenseClaimId == request.ExpenseClaimId
                                          && context.ExpenseClaims.Any(c => c.Id == r.ExpenseClaimId && c.MemberId == member.Id), cancellationToken);
            return new AccountingReceiptFile(receipt.Content.Data, receipt.ContentType, receipt.FileName);
        }
    }
}

// ---------- for the treasurer ----------

/// <summary>What members sent: with <paramref name="OpenOnly"/> what waits for a decision or for the payment, otherwise the last 200 of all.</summary>
public record GetExpenseClaims(int ClubId, bool OpenOnly) : IQuery<List<ExpenseClaimDto>>
{
    public class Handler(AppDbContext context) : IRequestHandler<GetExpenseClaims, List<ExpenseClaimDto>>
    {
        public async Task<List<ExpenseClaimDto>> Handle(GetExpenseClaims request, CancellationToken cancellationToken)
        {
            var query = context.ExpenseClaims.AsNoTracking().Where(c => c.ClubId == request.ClubId);
            if (request.OpenOnly)
                query = query.Where(c => c.Status == ExpenseClaimStatus.Submitted || c.Status == ExpenseClaimStatus.Question || c.Status == ExpenseClaimStatus.Approved);
            var claims = await query.OrderByDescending(c => c.SubmittedAt).ThenByDescending(c => c.Id).Take(200).ToListAsync(cancellationToken);
            return await ExpenseClaimMapper.ToDtos(context, request.ClubId, claims, forTreasurer: true, cancellationToken);
        }
    }
}

public enum ExpenseClaimDecision
{
    /// <summary>Accepted, paid and booked later.</summary>
    Approve,

    /// <summary>The member has to answer (needs a text).</summary>
    Ask,

    /// <summary>Needs a reason.</summary>
    Reject,
}

/// <summary>The treasurer approves a receipt, asks the member something or rejects it. The member is told.</summary>
public record DecideExpenseClaim(int ClubId, int UserId, int ExpenseClaimId, ExpenseClaimDecision Decision, string? Note, DateTimeOffset? SubmittedAt, DateTimeOffset Now) : ICommand<ExpenseClaimDto>
{
    public class Handler(AppDbContext context, IExpenseClaimPushNotifier notifier) : IRequestHandler<DecideExpenseClaim, ExpenseClaimDto>
    {
        public async Task<ExpenseClaimDto> Handle(DecideExpenseClaim request, CancellationToken cancellationToken)
        {
            await context.LockAccounting(request.ClubId, cancellationToken);
            var claim = await context.ExpenseClaims.SingleRequiredAsync(c => c.Id == request.ExpenseClaimId && c.ClubId == request.ClubId, cancellationToken);
            claim.EnsureSeen(request.SubmittedAt);
            var memberId = await context.GetClubMemberId(request.UserId, request.ClubId, cancellationToken);
            switch (request.Decision)
            {
                case ExpenseClaimDecision.Approve:
                    claim.Approve(request.Note, memberId, request.Now);
                    break;
                case ExpenseClaimDecision.Ask:
                    claim.Ask(request.Note, memberId, request.Now);
                    break;
                case ExpenseClaimDecision.Reject:
                    claim.Reject(request.Note, memberId, request.Now);
                    // Its member left: nobody else could ever delete it
                    if (claim.MemberId is null)
                    {
                        var dto = await ExpenseClaimMapper.ToDto(context, claim, forTreasurer: true, cancellationToken);
                        await ExpenseClaimFiles.RemoveClaims(context, [claim], cancellationToken);
                        await context.SaveChangesAsync(cancellationToken);
                        return dto with { Files = [] };
                    }
                    break;
                default:
                    throw new ArgumentOutOfRangeException(nameof(request), request.Decision, "Unknown decision.");
            }

            await context.SaveChangesAsync(cancellationToken);
            await notifier.ClaimDecided(claim.Id, request.UserId, cancellationToken);
            return await ExpenseClaimMapper.ToDto(context, claim, forTreasurer: true, cancellationToken);
        }
    }
}

/// <summary>Books the entry of a receipt a member sent (money paid back, or an invoice paid): its files become the receipts of the entry.</summary>
public record BookExpenseClaim(int ClubId, int UserId, int ExpenseClaimId, SaveAccountingEntryModel Model, DateTimeOffset? SubmittedAt, DateTimeOffset Now) : ICommand<AccountingEntryDetailDto>
{
    public class Handler(AppDbContext context, IExpenseClaimPushNotifier notifier) : IRequestHandler<BookExpenseClaim, AccountingEntryDetailDto>
    {
        public async Task<AccountingEntryDetailDto> Handle(BookExpenseClaim request, CancellationToken cancellationToken)
        {
            await context.LockAccounting(request.ClubId, cancellationToken);
            var claim = await context.ExpenseClaims.SingleRequiredAsync(c => c.Id == request.ExpenseClaimId && c.ClubId == request.ClubId, cancellationToken);
            claim.EnsureOpenForTreasurer();
            claim.EnsureSeen(request.SubmittedAt);

            // All files of the member belong to the entry, whatever the caller sent
            var files = await context.AccountingReceipts.Where(r => r.ClubId == request.ClubId && r.ExpenseClaimId == claim.Id && r.EntryId == null).Select(r => r.Id).ToListAsync(cancellationToken);
            var memberId = await context.GetClubMemberId(request.UserId, request.ClubId, cancellationToken);
            var model = request.Model with { ReceiptIds = files.Union(request.Model.ReceiptIds ?? []).ToList() };
            var entry = await AccountingEntryCreation.Create(context, request.ClubId, memberId, model, request.Now, cancellationToken, expenseClaimId: claim.Id);
            claim.MarkBooked(entry, memberId, request.Now);
            await context.SaveChangesAsync(cancellationToken);

            await notifier.ClaimDecided(claim.Id, request.UserId, cancellationToken);
            return await AccountingEntryDetails.Load(context, request.ClubId, entry.Id, cancellationToken);
        }
    }
}

internal static class ExpenseClaimBooking
{
    /// <summary>
    /// The entry of a receipt a member sent was cancelled: the receipt waits for the treasurer again, with its files. The caller saves.
    /// </summary>
    public static async Task EntryCancelled(AppDbContext context, AccountingEntry entry, CancellationToken cancellationToken)
    {
        var claim = await context.ExpenseClaims.SingleOrDefaultAsync(c => c.ClubId == entry.ClubId && c.EntryId == entry.Id, cancellationToken);
        if (claim is null)
            return;

        claim.EntryCancelled();
        foreach (var receipt in await context.AccountingReceipts.Where(r => r.ClubId == entry.ClubId && r.EntryId == entry.Id && r.ExpenseClaimId == claim.Id).ToListAsync(cancellationToken))
            receipt.Detach();
    }
}

internal static class ExpenseClaimFiles
{
    /// <summary>
    /// Nobody fills the club's storage: what a member sent and nobody booked has a limit, and so has all of it in the club. Measured by the sizes
    /// the request declares (the stream cannot be longer); the caller holds the accounting lock.
    /// </summary>
    public static async Task EnsureSpace(AppDbContext context, int clubId, int memberId, IReadOnlyList<IFormFile> files, List<int> removedIds, CancellationToken cancellationToken)
    {
        var unbooked = context.AccountingReceipts
            .Where(r => r.ClubId == clubId && r.EntryId == null && !removedIds.Contains(r.Id)
                        && context.ExpenseClaims.Any(c => c.Id == r.ExpenseClaimId && c.Status != ExpenseClaimStatus.Booked));
        var adding = files.Sum(f => f.Length);
        var ofMember = await unbooked.Where(r => context.ExpenseClaims.Any(c => c.Id == r.ExpenseClaimId && c.MemberId == memberId)).SumAsync(r => (long)r.Size, cancellationToken);
        if (ofMember + adding > ExpenseClaim.MaxUnbookedBytesPerMember)
            throw new PreconditionException(AccountingErrorCode.AccountingExpenseClaimStorageFull, [Megabytes(ExpenseClaim.MaxUnbookedBytesPerMember)], "Too much space.");
        if (await unbooked.SumAsync(r => (long)r.Size, cancellationToken) + adding > ExpenseClaim.MaxUnbookedBytesPerClub)
            throw new PreconditionException(AccountingErrorCode.AccountingExpenseClaimClubStorageFull, [Megabytes(ExpenseClaim.MaxUnbookedBytesPerClub)], "The club has too much waiting.");
    }

    private static string Megabytes(long bytes) => (bytes / (1024 * 1024)).ToString(CultureInfo.InvariantCulture);

    /// <summary>Removes claims with their files; a file that belongs to an entry stays there. The caller saves.</summary>
    public static async Task RemoveClaims(AppDbContext context, List<ExpenseClaim> claims, CancellationToken cancellationToken)
    {
        var ids = claims.ConvertAll(c => c.Id);
        foreach (var receipt in await context.AccountingReceipts.IgnoreQueryFilters().Where(r => r.ExpenseClaimId != null && ids.Contains(r.ExpenseClaimId.Value)).ToListAsync(cancellationToken))
        {
            if (receipt.EntryId is null)
                context.AccountingReceipts.Remove(receipt);
            else
                receipt.ForgetClaim();
        }
        context.ExpenseClaims.RemoveRange(claims);
    }

    /// <summary>
    /// Members leave the club or are deleted: receipts nobody accepted go with them (files, name, account). Approved ones stay until they are
    /// paid, booked and rejected ones lose the account (booked ones are part of the books). The caller saves.
    /// </summary>
    public static async Task RemoveMembers(AppDbContext context, IReadOnlyCollection<int> memberIds, CancellationToken cancellationToken)
    {
        var claims = await context.ExpenseClaims.IgnoreQueryFilters().Where(c => c.MemberId != null && memberIds.Contains(c.MemberId.Value)).ToListAsync(cancellationToken);
        if (claims.Count == 0)
            return;

        await RemoveClaims(context, claims.Where(c => c.Status is ExpenseClaimStatus.Submitted or ExpenseClaimStatus.Question or ExpenseClaimStatus.Rejected).ToList(), cancellationToken);
        foreach (var claim in claims)
            claim.MemberLeft();
    }

    /// <summary>1 to 5 files, with those kept from before, none too large. Checked before anything is read into memory.</summary>
    public static void EnsureValid(IReadOnlyList<IFormFile> files, int kept)
    {
        if (files.Count + kept is < 1 or > ExpenseClaim.MaxFiles)
            throw new PreconditionException(AccountingErrorCode.AccountingExpenseClaimFilesInvalid, [ExpenseClaim.MaxFiles.ToString(CultureInfo.InvariantCulture)], "One to five files.");
        if (files.Any(f => f.Length > AccountingReceipt.MaxSizeInBytes))
            throw new PreconditionException(AccountingErrorCode.AccountingReceiptTooLarge, [Megabytes(AccountingReceipt.MaxSizeInBytes)], "The file is too large.");
    }

    /// <summary>Only after <see cref="EnsureValid"/> and <see cref="EnsureSpace"/>.</summary>
    public static async Task<List<(string Name, byte[] Data)>> Read(IReadOnlyList<IFormFile> files, CancellationToken cancellationToken)
    {
        var result = new List<(string, byte[])>();
        foreach (var file in files)
        {
            await using var input = file.OpenReadStream();
            using var buffer = new MemoryStream();
            await input.CopyToAsync(buffer, cancellationToken);
            result.Add((file.FileName, buffer.ToArray()));
        }
        return result;
    }

    public static void Add(AppDbContext context, ExpenseClaim claim, List<(string Name, byte[] Data)> files, int memberId, DateTimeOffset now)
    {
        foreach (var (name, data) in files)
        {
            var receipt = new AccountingReceipt(claim.ClubId, name, data, memberId, now);
            receipt.BelongTo(claim);
            context.Add(receipt);
        }
    }
}

internal static class ExpenseClaimMapper
{
    public sealed record ClaimMember(int Id, string Name);

    public static async Task<ClaimMember> Member(AppDbContext context, int clubId, int userId, CancellationToken cancellationToken)
        => await (
               from member in context.ClubMembers
               join user in context.Users on member.UserId equals user.Id
               where member.UserId == userId && member.ClubId == clubId
               orderby member.Id
               select new ClaimMember(member.Id, user.FullName)
           ).FirstOrDefaultAsync(cancellationToken) ?? throw new EntityNotFoundException(typeof(ClubMember));

    public static async Task<ExpenseClaim.ClaimData> ToData(AppDbContext context, int clubId, SaveExpenseClaimModel model, CancellationToken cancellationToken)
        // A US club pays by check or to an account number: no IBAN there
        => new(model.Purpose, model.AmountCents, model.ReceiptDate, (ExpensePaidBy)model.PaidBy,
            (await context.GetAccountingRegion(clubId, cancellationToken)).IsUnitedStates ? null : model.Iban);

    public static async Task<ExpenseClaimDto> ToDto(AppDbContext context, ExpenseClaim claim, bool forTreasurer, CancellationToken cancellationToken)
        => (await ToDtos(context, claim.ClubId, [claim], forTreasurer, cancellationToken))[0];

    public static async Task<List<ExpenseClaimDto>> ToDtos(AppDbContext context, int clubId, List<ExpenseClaim> claims, bool forTreasurer, CancellationToken cancellationToken)
    {
        var ids = claims.Select(c => c.Id).ToList();
        var files = await context.AccountingReceipts.AsNoTracking()
            .Where(r => r.ClubId == clubId && r.ExpenseClaimId != null && ids.Contains(r.ExpenseClaimId.Value))
            .OrderBy(r => r.Id)
            .ToListAsync(cancellationToken);
        var entryIds = forTreasurer ? claims.Where(c => c.EntryId is not null).Select(c => c.EntryId!.Value).ToList() : [];
        var numbers = await context.AccountingEntries.Where(e => entryIds.Contains(e.Id)).ToDictionaryAsync(e => e.Id, e => e.Number, cancellationToken);

        return claims.ConvertAll(claim => new ExpenseClaimDto
        {
            Id = claim.Id,
            MemberId = claim.MemberId,
            MemberName = claim.MemberName,
            Purpose = claim.Purpose,
            AmountCents = claim.AmountCents,
            ReceiptDate = claim.ReceiptDate,
            PaidBy = (global::Bookennis.Shared.Controller.Accounting.ExpensePaidBy)claim.PaidBy,
            Iban = claim.Iban,
            Status = (global::Bookennis.Shared.Controller.Accounting.ExpenseClaimStatus)claim.Status,
            SubmittedAt = claim.SubmittedAt,
            Note = claim.Note,
            DecidedAt = claim.DecidedAt,
            // The books are not the member's business: only that it was booked
            EntryId = forTreasurer ? claim.EntryId : null,
            EntryNumber = forTreasurer && claim.EntryId is { } entryId ? numbers.GetValueOrDefault(entryId) : null,
            Files = files.Where(f => f.ExpenseClaimId == claim.Id).Select(f => f.ToDto(null, new Dictionary<int, string>()) with { EntryId = null }).ToList(),
        });
    }
}

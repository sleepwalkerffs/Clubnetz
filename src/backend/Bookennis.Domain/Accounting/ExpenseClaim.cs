using System.Globalization;
using Bookennis.Domain.Base;
using Bookennis.Domain.Exceptions;

namespace Bookennis.Domain.Accounting;

/// <summary>Keep in sync with <c>Bookennis.Shared.Controller.Accounting.ExpenseClaimStatus</c>.</summary>
public enum ExpenseClaimStatus
{
    /// <summary>Waits for the treasurer.</summary>
    Submitted = 0,

    /// <summary>The treasurer asked something: the member answers by changing and sending it again.</summary>
    Question = 1,

    /// <summary>Accepted, but not paid and booked yet.</summary>
    Approved = 2,

    /// <summary>In the books.</summary>
    Booked = 3,

    Rejected = 4,
}

/// <summary>Keep in sync with <c>Bookennis.Shared.Controller.Accounting.ExpensePaidBy</c>.</summary>
public enum ExpensePaidBy
{
    /// <summary>The member paid and gets the money back.</summary>
    Member = 0,

    /// <summary>The club pays (an open invoice) or has paid.</summary>
    Club = 1,
}

/// <summary>
/// A receipt a member sends to the treasurer: they bought something for the club, or got an invoice the club has to pay. The treasurer books
/// it, approves it to pay later, asks back or rejects it. The files are <see cref="AccountingReceipt"/>s that become receipts of the entry.
/// </summary>
public class ExpenseClaim : TenantDomainEntity, IAggregateRoot
{
    public const int MaxPurposeLength = 200;
    public const int MaxNoteLength = 500;
    public const int MaxFiles = 5;
    public const int MaxMemberNameLength = 120;

    /// <summary>What a member can have waiting at once: nobody fills the club's storage.</summary>
    public const int MaxOpenPerMember = 30;

    /// <summary>The same for the size of the files of all receipts that are not booked, rejected ones too.</summary>
    public const long MaxUnbookedBytesPerMember = 50L * 1024 * 1024;

    /// <summary>And for all members of a club together: every active member may send.</summary>
    public const long MaxUnbookedBytesPerClub = 2L * 1024 * 1024 * 1024;

#pragma warning disable CS8618
    private ExpenseClaim() { }
#pragma warning restore CS8618

    public ExpenseClaim(int clubId, int memberId, string memberName, ClaimData data, DateTimeOffset now)
    {
        ClubId = clubId;
        MemberId = memberId;
        MemberName = memberName.Length > MaxMemberNameLength ? memberName[..MaxMemberNameLength] : memberName;
        Apply(data);
        Status = ExpenseClaimStatus.Submitted;
        SubmittedAt = now;
    }

    public record ClaimData(string? Purpose, int AmountCents, DateOnly ReceiptDate, ExpensePaidBy PaidBy, string? Iban);

    /// <summary>Who sent it; <c>null</c> once the member left the club (the name stays).</summary>
    public int? MemberId { get; private set; }

    public string MemberName { get; private set; }
    public string Purpose { get; private set; } = "";
    public int AmountCents { get; private set; }
    public DateOnly ReceiptDate { get; private set; }
    public ExpensePaidBy PaidBy { get; private set; }

    /// <summary>Where the member wants the money (only when they paid).</summary>
    public string? Iban { get; private set; }

    public ExpenseClaimStatus Status { get; private set; }
    public DateTimeOffset SubmittedAt { get; private set; }

    /// <summary>The question or the reason of the treasurer.</summary>
    public string? Note { get; private set; }

    public DateTimeOffset? DecidedAt { get; private set; }
    public int? DecidedByMemberId { get; private set; }

    /// <summary>The entry that books it.</summary>
    public int? EntryId { get; private set; }

    /// <summary>The member can still change or take it back.</summary>
    public bool IsOpenForMember => Status is ExpenseClaimStatus.Submitted or ExpenseClaimStatus.Question;

    /// <summary>The treasurer can still decide.</summary>
    public bool IsOpenForTreasurer => IsOpenForMember || Status == ExpenseClaimStatus.Approved;

    /// <summary>The member changes it and sends it again (also the answer to a question).</summary>
    public void Resubmit(ClaimData data, DateTimeOffset now)
    {
        EnsureOpenForMember();
        Apply(data);
        Status = ExpenseClaimStatus.Submitted;
        SubmittedAt = now;
    }

    public void EnsureOpenForMember()
    {
        if (!IsOpenForMember)
            throw NotOpen();
    }

    /// <summary>A rejected receipt can go, too: it may be a private one, sent by mistake. An approved or booked one is the club's.</summary>
    public void EnsureDeletableByMember()
    {
        if (!IsOpenForMember && Status != ExpenseClaimStatus.Rejected)
            throw NotOpen();
    }

    /// <summary>
    /// The treasurer decides about what they saw: sent again in the meantime (another amount, account or file), they look at it first.
    /// </summary>
    public void EnsureSeen(DateTimeOffset? submittedAt)
    {
        if (submittedAt is not { } seen || (SubmittedAt - seen).Duration() > TimeSpan.FromMilliseconds(1))
            throw new PreconditionException(AccountingErrorCode.AccountingExpenseClaimChanged, "The receipt was changed in the meantime.");
    }

    /// <summary>The member leaves: only an approved receipt that is still to be paid needs the account.</summary>
    public void MemberLeft()
    {
        if (Status is ExpenseClaimStatus.Booked or ExpenseClaimStatus.Rejected)
            Iban = null;
    }

    public void EnsureOpenForTreasurer()
    {
        if (!IsOpenForTreasurer)
            throw NotOpen();
    }

    public void Approve(string? note, int? byMemberId, DateTimeOffset now)
    {
        EnsureOpenForMember();
        Decide(ExpenseClaimStatus.Approved, note, false, byMemberId, now);
    }

    public void Ask(string? question, int? byMemberId, DateTimeOffset now)
    {
        EnsureOpenForTreasurer();
        Decide(ExpenseClaimStatus.Question, question, true, byMemberId, now);
    }

    public void Reject(string? reason, int? byMemberId, DateTimeOffset now)
    {
        EnsureOpenForTreasurer();
        Decide(ExpenseClaimStatus.Rejected, reason, true, byMemberId, now);
        // Nothing is paid: nobody needs the account
        Iban = null;
    }

    public void MarkBooked(AccountingEntry entry, int? byMemberId, DateTimeOffset now)
    {
        EnsureOpenForTreasurer();
        Status = ExpenseClaimStatus.Booked;
        EntryId = entry.Id;
        // The member left before the money was paid: nobody needs the account any more
        if (MemberId is null)
            Iban = null;
        DecidedAt = now;
        DecidedByMemberId = byMemberId;
    }

    /// <summary>Its entry was cancelled: it can be booked again.</summary>
    public void EntryCancelled()
    {
        if (Status != ExpenseClaimStatus.Booked)
            return;
        Status = ExpenseClaimStatus.Approved;
        EntryId = null;
    }

    private void Decide(ExpenseClaimStatus status, string? note, bool noteRequired, int? byMemberId, DateTimeOffset now)
    {
        var text = string.IsNullOrWhiteSpace(note) ? null : note.Trim();
        if (noteRequired && text is null || text?.Length > MaxNoteLength)
            throw new PreconditionException(AccountingErrorCode.AccountingExpenseClaimNoteInvalid, [MaxNoteLength.ToString(CultureInfo.InvariantCulture)], "A note is needed.");
        Status = status;
        Note = text;
        DecidedAt = now;
        DecidedByMemberId = byMemberId;
    }

    private void Apply(ClaimData data)
    {
        var purpose = data.Purpose?.Trim();
        if (string.IsNullOrEmpty(purpose) || purpose.Length > MaxPurposeLength)
            throw new PreconditionException(AccountingErrorCode.AccountingTextInvalid, [MaxPurposeLength.ToString(CultureInfo.InvariantCulture)], "Invalid purpose.");
        if (data.AmountCents is <= 0 or > AccountingEntry.MaxAmountCents)
            throw new PreconditionException(AccountingErrorCode.AccountingAmountInvalid, [(AccountingEntry.MaxAmountCents / 100).ToString(CultureInfo.InvariantCulture)], "Invalid amount.");
        if (!Enum.IsDefined(data.PaidBy))
            throw new ArgumentOutOfRangeException(nameof(data), data.PaidBy, "Unknown payer.");

        Purpose = purpose;
        AmountCents = data.AmountCents;
        ReceiptDate = data.ReceiptDate;
        PaidBy = data.PaidBy;
        Iban = data.PaidBy == ExpensePaidBy.Member ? IbanNumber.Normalize(data.Iban) : null;
    }

    private static PreconditionException NotOpen() => new(AccountingErrorCode.AccountingExpenseClaimNotOpen, "The receipt was decided already.");
}

using System.Globalization;
using System.Net.Mail;
using Bookennis.Domain.Accounting;
using Bookennis.Domain.User;

namespace Bookennis.Domain.Members.Import;

/// <summary>One row of the file, as the admin mapped its columns. Every value is the text of the cell.</summary>
public record MemberImportRow(
    int RowNumber,
    string? FirstName,
    string? LastName,
    string? Email,
    string? Birthday,
    string? Gender,
    string? Street,
    string? ZipCode,
    string? City,
    string? ParentEmail,
    int? ParentRowNumber = null);

/// <summary>An account that already exists with an email of the file.</summary>
/// <remarks>
/// <c>MemberId</c>: Its <see cref="ClubMember"/> in the importing club, <c>null</c> when it is no member there yet.<br/>
/// </remarks>
public record MemberImportAccount(int UserId, string FullName, int? MemberId);

/// <summary>A member of the club without an own email (a child): the file is matched against them by name and birthday.</summary>
public record MemberImportExistingChild(int MemberId, string FirstName, string LastName, DateOnly Birthday);

public enum MemberImportRowStatus
{
    /// <summary>A new account and a new member.</summary>
    New,
    /// <summary>
    /// The email has an account that is no member of the club yet: the person is invited to join (<see cref="ClubJoinInvitation"/>), the
    /// club is not told about the account (the preview shows the row as <see cref="New"/>).
    /// </summary>
    ExistingAccount,
    /// <summary>Already a member of the club: nothing is changed.</summary>
    AlreadyMember,
    /// <summary>A new child: an account without login that belongs to the parent, in the parent's family.</summary>
    NewChild,
    /// <summary>Not imported, see the issues.</summary>
    Skipped,
}

public enum MemberImportIssue
{
    // Errors: the row is skipped
    MissingFirstName,
    MissingLastName,
    MissingBirthday,
    InvalidBirthday,
    MissingEmail,
    InvalidEmail,
    /// <summary>An adult earlier in the file has the same email (couples): an email can only belong to one account.</summary>
    EmailUsedByOtherRow,
    /// <summary>The same person is in the file twice.</summary>
    DuplicateRow,
    /// <summary>A child whose parent could not be found: a child's account must belong to a parent.</summary>
    ChildWithoutParent,

    // Warnings: the row is imported
    /// <summary>The gender was empty or not understood, the default was taken.</summary>
    GenderDefaulted,
    /// <summary>A child's own email is not stored: children have no login, their parent is reached instead.</summary>
    ChildEmailIgnored,
    /// <summary>The member with the email has another name than the row: the member keeps the name.</summary>
    AccountNameDiffers,
}

/// <summary>The parent a child of the file is linked to: an adult row of the file or a member of the club.</summary>
public record MemberImportParent(int? RowNumber, int? MemberId, int? UserId, string Name);

/// <remarks>
/// <c>OtherRowNumber</c>: The earlier row with the same email or person (<see cref="MemberImportIssue.EmailUsedByOtherRow"/>, <see cref="MemberImportIssue.DuplicateRow"/>).<br/>
/// </remarks>
public record MemberImportPlanRow(
    int RowNumber,
    MemberImportRowStatus Status,
    IReadOnlyList<MemberImportIssue> Issues,
    string FirstName,
    string LastName,
    string? Email,
    DateOnly? Birthday,
    Gender Gender,
    bool IsChild,
    string Street,
    string ZipCode,
    string City,
    MemberImportAccount? Account,
    int? ExistingChildMemberId,
    MemberImportParent? Parent,
    int? OtherRowNumber)
{
    public bool IsImported => Status is MemberImportRowStatus.New or MemberImportRowStatus.ExistingAccount or MemberImportRowStatus.NewChild;
    public bool IsSkipped => Status == MemberImportRowStatus.Skipped;
}

/// <summary>
/// Decides for every row of a member import what happens to it, without touching the database (the handlers load what it needs).
/// Adults are matched by email; children (under 18 on the club's today) have no login: they are matched by name and birthday and
/// linked to a parent (the chosen row, the parent email column, or an adult with the same email).
/// </summary>
public static class MemberImportPlanner
{
    public const int MaxRows = 3000;
    public const int AdultAge = 18;

    public static IReadOnlyList<MemberImportPlanRow> Plan(
        IReadOnlyList<MemberImportRow> rows,
        Gender defaultGender,
        DateOnly today,
        bool monthFirst,
        IReadOnlyDictionary<string, MemberImportAccount> accountsByEmail,
        IReadOnlyList<MemberImportExistingChild> existingChildren)
    {
        var planned = new List<Draft>(rows.Count);
        var adultsByEmail = new Dictionary<string, Draft>(StringComparer.Ordinal);
        var childKeys = new HashSet<(string, string, DateOnly)>();

        foreach (var row in rows)
        {
            var draft = Read(row, defaultGender, today, monthFirst);
            planned.Add(draft);
            if (draft.Errors.Count > 0)
                continue;

            if (draft.IsChild)
            {
                var key = (Key(draft.FirstName), Key(draft.LastName), draft.Birthday!.Value);
                if (!childKeys.Add(key))
                {
                    draft.Errors.Add(MemberImportIssue.DuplicateRow);
                    continue;
                }

                var existing = existingChildren.FirstOrDefault(c => Key(c.FirstName) == key.Item1 && Key(c.LastName) == key.Item2 && c.Birthday == key.Item3);
                if (existing is not null)
                    draft.ExistingChildMemberId = existing.MemberId;
                continue;
            }

            var email = NormalizeEmail(draft.Email!);
            if (adultsByEmail.TryGetValue(email, out var first))
            {
                var samePerson = Key(first.FirstName) == Key(draft.FirstName) && Key(first.LastName) == Key(draft.LastName);
                draft.Errors.Add(samePerson ? MemberImportIssue.DuplicateRow : MemberImportIssue.EmailUsedByOtherRow);
                draft.OtherRowNumber = first.Row.RowNumber;
                continue;
            }

            adultsByEmail[email] = draft;
            if (accountsByEmail.TryGetValue(email, out var account))
            {
                draft.Account = account;
                // Only for members: the club must learn nothing about accounts that are not in it
                if (account.MemberId is not null && Key(account.FullName) != Key($"{draft.FirstName} {draft.LastName}"))
                    draft.Warnings.Add(MemberImportIssue.AccountNameDiffers);
            }
        }

        var adultsByRow = planned.Where(d => d is { IsChild: false, Errors.Count: 0 }).ToDictionary(d => d.Row.RowNumber);
        foreach (var child in planned.Where(d => d is { IsChild: true, Errors.Count: 0 } && d.ExistingChildMemberId is null))
        {
            child.Parent = FindParent(child, adultsByRow, adultsByEmail, accountsByEmail);
            if (child.Parent is null)
                child.Errors.Add(MemberImportIssue.ChildWithoutParent);

            // Old systems often give a child the parent's address. An own address is no login: the parent's account is reached instead.
            // Only members of the club count: whether an address has an account outside the club must not change the warning.
            if (child.Email is { } email && !adultsByEmail.ContainsKey(NormalizeEmail(email))
                && !(accountsByEmail.TryGetValue(NormalizeEmail(email), out var account) && account.MemberId is not null))
                child.Warnings.Add(MemberImportIssue.ChildEmailIgnored);
        }

        return planned.ConvertAll(d => d.ToPlanRow());
    }

    /// <summary>How Identity compares emails (<c>UpperInvariantLookupNormalizer</c>): the handlers look the accounts up with the same key.</summary>
    public static string NormalizeEmail(string email) => email.Trim().Normalize().ToUpperInvariant();

    /// <summary>
    /// A valid address the account can be created with: Identity's default user name characters only (the user name is the email),
    /// otherwise setting the password would fail later.
    /// </summary>
    public static bool IsValidEmail(string value)
        => value.Length <= 254
           && value.All(c => c is >= 'a' and <= 'z' or >= 'A' and <= 'Z' or >= '0' and <= '9' or '-' or '.' or '_' or '@' or '+')
           && MailAddress.TryCreate(value, out var address)
           && address.Address == value
           && address.Host.Contains('.', StringComparison.Ordinal);

    /// <summary>"m", "Herr", "male", "w", "Frau", "female", "d", "divers", ...: <c>null</c> when it is not understood.</summary>
    public static Gender? ParseGender(string? value)
    {
        var text = value?.Trim().TrimEnd('.').ToLowerInvariant();
        return text switch
        {
            "m" or "male" or "man" or "mann" or "männlich" or "maennlich" or "herr" or "hr" or "mr" or "boy" or "junge" or "1" => Gender.Male,
            "w" or "f" or "female" or "woman" or "frau" or "weiblich" or "fr" or "mrs" or "ms" or "miss" or "girl" or "mädchen" or "maedchen" or "2" => Gender.Female,
            "d" or "x" or "diverse" or "divers" or "other" or "non-binary" or "nonbinary" or "3" => Gender.Diverse,
            _ => null,
        };
    }

    /// <summary>The cell of a date column: ISO (what the file reader writes for date cells), the European and, for US clubs, the US formats.</summary>
    public static DateOnly? ParseBirthday(string? value, bool monthFirst)
    {
        if (string.IsNullOrWhiteSpace(value))
            return null;

        var text = value.Trim();
        if (DateOnly.TryParseExact(text, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var iso))
            return iso;

        return BankStatementReader.Csv.ParseDate(text, monthFirst);
    }

    private static Draft Read(MemberImportRow row, Gender defaultGender, DateOnly today, bool monthFirst)
    {
        var draft = new Draft(row)
        {
            FirstName = Clean(row.FirstName),
            LastName = Clean(row.LastName),
            Email = string.IsNullOrWhiteSpace(row.Email) ? null : row.Email.Trim(),
        };

        if (draft.FirstName.Length == 0)
            draft.Errors.Add(MemberImportIssue.MissingFirstName);
        if (draft.LastName.Length == 0)
            draft.Errors.Add(MemberImportIssue.MissingLastName);

        if (string.IsNullOrWhiteSpace(row.Birthday))
            draft.Errors.Add(MemberImportIssue.MissingBirthday);
        else
        {
            draft.Birthday = ParseBirthday(row.Birthday, monthFirst);
            if (draft.Birthday is not { } birthday || birthday > today || birthday.Year < 1900)
            {
                draft.Birthday = null;
                draft.Errors.Add(MemberImportIssue.InvalidBirthday);
            }
        }

        draft.IsChild = draft.Birthday is { } born && born > today.AddYears(-AdultAge);

        var gender = ParseGender(row.Gender);
        draft.Gender = gender ?? defaultGender;
        if (gender is null)
            draft.Warnings.Add(MemberImportIssue.GenderDefaulted);

        if (draft.IsChild)
        {
            // The email of a child is checked once the parents are known (ChildEmailIgnored)
        }
        else if (draft.Email is null)
            draft.Errors.Add(MemberImportIssue.MissingEmail);
        else if (!IsValidEmail(draft.Email))
            draft.Errors.Add(MemberImportIssue.InvalidEmail);

        draft.Street = Clean(row.Street);
        draft.ZipCode = Clean(row.ZipCode);
        draft.City = Clean(row.City);
        return draft;
    }

    private static MemberImportParent? FindParent(
        Draft child,
        Dictionary<int, Draft> adultsByRow,
        Dictionary<string, Draft> adultsByEmail,
        IReadOnlyDictionary<string, MemberImportAccount> accountsByEmail)
    {
        // The admin picked the parent in the preview
        if (child.Row.ParentRowNumber is { } parentRow)
            return adultsByRow.TryGetValue(parentRow, out var chosen) ? ParentOf(chosen) : null;

        foreach (var email in new[] { child.Row.ParentEmail, child.Email })
        {
            if (string.IsNullOrWhiteSpace(email))
                continue;

            var key = NormalizeEmail(email);
            if (adultsByEmail.TryGetValue(key, out var adult))
                return ParentOf(adult);

            // A parent who is a member of the club already and not in the file
            if (accountsByEmail.TryGetValue(key, out var account) && account.MemberId is { } memberId)
                return new MemberImportParent(null, memberId, account.UserId, account.FullName);
        }

        return null;
    }

    /// <summary>A parent of the file is shown with the name of the row: the club must learn nothing about accounts that are not in it.</summary>
    private static MemberImportParent ParentOf(Draft adult)
        => new(adult.Row.RowNumber, adult.Account?.MemberId, adult.Account?.UserId, $"{adult.FirstName} {adult.LastName}");

    private static string Clean(string? value) => string.Join(' ', (value ?? string.Empty).Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));

    private static string Key(string value) => Clean(value).ToUpperInvariant();

    private sealed class Draft(MemberImportRow row)
    {
        public MemberImportRow Row { get; } = row;
        public string FirstName { get; init; } = string.Empty;
        public string LastName { get; init; } = string.Empty;
        public string? Email { get; init; }
        public DateOnly? Birthday { get; set; }
        public Gender Gender { get; set; }
        public bool IsChild { get; set; }
        public string Street { get; set; } = string.Empty;
        public string ZipCode { get; set; } = string.Empty;
        public string City { get; set; } = string.Empty;
        public MemberImportAccount? Account { get; set; }
        public int? ExistingChildMemberId { get; set; }
        public MemberImportParent? Parent { get; set; }
        public int? OtherRowNumber { get; set; }
        public List<MemberImportIssue> Errors { get; } = [];
        public List<MemberImportIssue> Warnings { get; } = [];

        public MemberImportPlanRow ToPlanRow()
        {
            var status = Errors.Count > 0 ? MemberImportRowStatus.Skipped
                : IsChild ? ExistingChildMemberId is null ? MemberImportRowStatus.NewChild : MemberImportRowStatus.AlreadyMember
                : Account?.MemberId is not null ? MemberImportRowStatus.AlreadyMember
                : Account is not null ? MemberImportRowStatus.ExistingAccount
                : MemberImportRowStatus.New;

            return new MemberImportPlanRow(
                Row.RowNumber, status, [.. Errors, .. Warnings], FirstName, LastName, IsChild ? null : Email, Birthday, Gender, IsChild,
                Street, ZipCode, City, Account, ExistingChildMemberId, Parent, OtherRowNumber);
        }
    }
}

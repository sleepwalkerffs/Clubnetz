using Bookennis.Shared.Controller.Shared;

namespace Bookennis.Shared.Controller.Members;

/// <summary>The sheets of an uploaded Excel or CSV file (a CSV file is one sheet), every cell as text; dates as <c>yyyy-MM-dd</c>.</summary>
public record ReadMemberImportFileResult(List<MemberImportSheet> Sheets);

/// <remarks>
/// <c>Rows</c>: The non-empty rows, all with the same number of cells.<br/>
/// </remarks>
public record MemberImportSheet(string Name, List<List<string>> Rows);

/// <summary>One row of the file, as the admin mapped its columns (the cell texts). <see cref="ParentRowNumber"/>: the parent the admin picked for a child.</summary>
public record MemberImportRowModel(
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
    int? ParentRowNumber);

/// <remarks>
/// <c>DefaultGender</c>: For rows whose gender is empty or not understood.<br/>
/// <c>EnrollInActiveSeason</c>: The members the import adds are enrolled in the active season, without a welcome email.<br/>
/// <c>ConfirmedProcessingAllowed</c>: The admin confirms the club may process the members' data in Clubnetz.<br/>
/// </remarks>
public record MemberImportRequest(List<MemberImportRowModel> Rows, Gender DefaultGender, bool EnrollInActiveSeason, bool ConfirmedProcessingAllowed);

/// <summary>
/// What the import does with a row. Unlike <c>Bookennis.Domain.Members.Import.MemberImportRowStatus</c> there is no "existing account":
/// the club is never told whether an email is registered, such a row is <see cref="New"/> (the person is invited to join).
/// </summary>
public enum MemberImportRowStatus
{
    New,
    AlreadyMember,
    NewChild,
    Skipped,
}

/// <summary>Keep in sync with <c>Bookennis.Domain.Members.Import.MemberImportIssue</c>.</summary>
public enum MemberImportIssue
{
    MissingFirstName,
    MissingLastName,
    MissingBirthday,
    InvalidBirthday,
    MissingEmail,
    InvalidEmail,
    EmailUsedByOtherRow,
    DuplicateRow,
    ChildWithoutParent,
    GenderDefaulted,
    ChildEmailIgnored,
    AccountNameDiffers,
}

/// <remarks>
/// <c>AccountName</c>: The name of the member of the club the email belongs to (<see cref="MemberImportRowStatus.AlreadyMember"/>).<br/>
/// <c>ParentRowNumber</c>: The parent of a child when it is a row of the file.<br/>
/// <c>ParentName</c>: The parent of a child (a row of the file or a member of the club).<br/>
/// <c>OtherRowNumber</c>: The earlier row with the same email or person.<br/>
/// </remarks>
public record MemberImportPreviewRow(
    int RowNumber,
    MemberImportRowStatus Status,
    List<MemberImportIssue> Issues,
    string FirstName,
    string LastName,
    string? Email,
    DateOnly? Birthday,
    Gender Gender,
    bool IsChild,
    string? AccountName,
    int? ParentRowNumber,
    string? ParentName,
    int? OtherRowNumber);

/// <remarks>
/// <c>ActiveSeason</c>: The season new members can be enrolled in; <c>null</c> when the club has no active season.<br/>
/// </remarks>
public record MemberImportPreviewResult(List<MemberImportPreviewRow> Rows, MemberImportSeason? ActiveSeason)
{
    public int Count(MemberImportRowStatus status) => Rows.Count(r => r.Status == status);

    /// <summary>The members the import adds to the club (they are billed per member).</summary>
    public int NewMembers => Rows.Count(r => r.Status is MemberImportRowStatus.New or MemberImportRowStatus.NewChild);
}

public record MemberImportSeason(int Id, DateOnly From, DateOnly To);

/// <remarks>
/// <c>Adults</c>: Adults added, as members or (people with an account already) invited to join; the result does not tell them apart.<br/>
/// <c>Children</c>: New children, each in the family of their parent.<br/>
/// <c>Enrolled</c>: Whether the people added were enrolled in the active season.<br/>
/// All counts are as planned (as the preview showed them): what really happened differs for people with an account, and the club must not
/// learn who they are. Children of such a person are added by importing the file again once the parent joined.<br/>
/// </remarks>
public record ImportMembersResult(int Adults, int Children, bool Enrolled, int Skipped);

/// <remarks>
/// Counts the people the club imported who can't use the club yet (members without a password and people invited to join).<br/>
/// <c>NotInvited</c>: Never sent an invitation.<br/>
/// <c>Invited</c>: Invited, but they haven't set a password or joined yet.<br/>
/// <c>ReminderDue</c>: Of those, the ones who may get a reminder now (last email at least a day ago, fewer than three emails).<br/>
/// <c>NextReminderAt</c>: When nobody is due yet: when the next reminder is possible; <c>null</c> when no reminder is left.<br/>
/// </remarks>
public record MemberInvitationStatus(int NotInvited, int Invited, int ReminderDue, DateTimeOffset? NextReminderAt);

/// <remarks>
/// <c>Reminders</c>: Remind those due for a reminder instead of inviting those never invited.<br/>
/// </remarks>
public record SendMemberInvitationsRequest(bool Reminders);

public record SendMemberInvitationsResult(int Sent);

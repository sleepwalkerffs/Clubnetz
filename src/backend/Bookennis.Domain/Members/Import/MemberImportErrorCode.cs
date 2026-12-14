namespace Bookennis.Domain.Members.Import;

public enum MemberImportErrorCode
{
    /// <summary>The file is no Excel workbook or CSV file, or it can't be read.</summary>
    MemberImportFileInvalid,
    /// <summary>The file is larger than <c>ReadMemberImportFile.MaxFileSize</c>.</summary>
    MemberImportFileTooLarge,
    /// <summary>More rows than <see cref="MemberImportPlanner.MaxRows"/>; detail 0: the limit.</summary>
    MemberImportTooManyRows,
    /// <summary>No row of the import would add a member.</summary>
    MemberImportNothingToImport,
    /// <summary>Enrolling in the active season was asked for, but the club has no active season.</summary>
    MemberImportNoActiveSeason,
    /// <summary>The admin did not confirm that the club may process the members' data in Clubnetz.</summary>
    MemberImportProcessingNotConfirmed,
}

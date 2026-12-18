using System.Globalization;
using System.Text;
using Bookennis.Domain.Accounting;
using Bookennis.Domain.Exceptions;
using Bookennis.Domain.Members.Import;
using Bookennis.Shared.Controller.Members;
using ClosedXML.Excel;

namespace Bookennis.Api.Business.Members.Import;

/// <summary>
/// Reads the sheets of a member list another system exported (Excel workbook or CSV), every cell as text, so the admin can map the
/// columns in the app. Nothing is stored: the app sends the mapped rows to <see cref="PreviewMemberImport"/> and <see cref="ImportMembers"/>.
/// </summary>
public record ReadMemberImportFile(string FileName, byte[] Data) : IQuery<ReadMemberImportFileResult>
{
    public const int MaxFileSize = 5 * 1024 * 1024;
    public const int MaxColumns = 60;

    /// <summary>The header and a few title rows above it may come on top of the members.</summary>
    public const int MaxSheetRows = MemberImportPlanner.MaxRows + 20;

    public class Handler : IRequestHandler<ReadMemberImportFile, ReadMemberImportFileResult>
    {
        public Task<ReadMemberImportFileResult> Handle(ReadMemberImportFile request, CancellationToken cancellationToken)
        {
            if (request.Data.Length > MaxFileSize)
                throw new PreconditionException(MemberImportErrorCode.MemberImportFileTooLarge, "The file is too large.");

            var extension = Path.GetExtension(request.FileName).ToLowerInvariant();
            var sheets = extension switch
            {
                ".xlsx" or ".xlsm" => ReadWorkbook(request.Data),
                ".csv" or ".txt" or ".tsv" => [ReadCsv(request.FileName, request.Data)],
                _ => throw new PreconditionException(MemberImportErrorCode.MemberImportFileInvalid, "Only Excel workbooks (.xlsx) and CSV files can be imported."),
            };

            sheets = sheets.Where(s => s.Rows.Count > 0).ToList();
            if (sheets.Count == 0)
                throw new PreconditionException(MemberImportErrorCode.MemberImportFileInvalid, "The file is empty.");

            return Task.FromResult(new ReadMemberImportFileResult(sheets));
        }

        private static List<MemberImportSheet> ReadWorkbook(byte[] data)
        {
            XLWorkbook workbook;
            try
            {
                workbook = new XLWorkbook(new MemoryStream(data));
            }
            catch (Exception e) when (e is not OperationCanceledException)
            {
                // Old .xls files, password protected or broken workbooks
                throw new PreconditionException(MemberImportErrorCode.MemberImportFileInvalid, "The workbook can't be read.");
            }

            using (workbook)
            {
                var sheets = new List<MemberImportSheet>();
                foreach (var worksheet in workbook.Worksheets)
                {
                    var used = worksheet.RangeUsed();
                    if (used is null)
                        continue;

                    var firstColumn = used.FirstColumn().ColumnNumber();
                    var lastColumn = Math.Min(used.LastColumn().ColumnNumber(), firstColumn + MaxColumns - 1);
                    var rows = new List<List<string>>();
                    // Only the rows with content: a value in A1 and one in the last row of the sheet must not cost a million empty rows
                    foreach (var row in worksheet.RowsUsed())
                    {
                        var cells = new List<string>(lastColumn - firstColumn + 1);
                        for (var column = firstColumn; column <= lastColumn; column++)
                            cells.Add(CellText(row.Cell(column)));

                        if (cells.Any(c => c.Length > 0))
                            rows.Add(cells);
                        if (rows.Count > MaxSheetRows)
                            throw TooManyRows();
                    }

                    sheets.Add(new MemberImportSheet(worksheet.Name, Trim(rows)));
                }

                return sheets;
            }
        }

        private static string CellText(IXLCell cell)
        {
            try
            {
                // Dates in ISO: the planner reads them without guessing the order of day and month
                if (cell.DataType == XLDataType.DateTime)
                    return cell.GetDateTime().ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

                // A number as it is shown (zip codes, member numbers) and never as "1E+15"
                var text = cell.DataType == XLDataType.Number && cell.Style.NumberFormat.NumberFormatId == 0 && string.IsNullOrEmpty(cell.Style.NumberFormat.Format)
                    ? cell.GetDouble().ToString("0.##########", CultureInfo.InvariantCulture)
                    : cell.GetFormattedString();
                return Clean(text);
            }
            catch (Exception e) when (e is not OperationCanceledException)
            {
                // A formula that can't be evaluated
                return string.Empty;
            }
        }

        private static MemberImportSheet ReadCsv(string fileName, byte[] data)
        {
            var parsed = BankStatementReader.Csv.Parse(Decode(data));
            if (parsed.Count > MaxSheetRows)
                throw TooManyRows();

            var rows = parsed.Select(r => r.Take(MaxColumns).Select(Clean).ToList()).Where(r => r.Any(c => c.Length > 0)).ToList();
            var width = rows.Count == 0 ? 0 : rows.Max(r => r.Count);
            foreach (var row in rows)
                row.AddRange(Enumerable.Repeat(string.Empty, width - row.Count));

            return new MemberImportSheet(Path.GetFileNameWithoutExtension(fileName), Trim(rows));
        }

        /// <summary>UTF-8 (with or without BOM); older programs still export Windows-1252, read as Latin-1 then.</summary>
        private static string Decode(byte[] data)
        {
            try
            {
                return new UTF8Encoding(false, true).GetString(data).TrimStart('﻿');
            }
            catch (DecoderFallbackException)
            {
                return Encoding.Latin1.GetString(data);
            }
        }

        /// <summary>Drops the columns that are empty in every row at the right end.</summary>
        private static List<List<string>> Trim(List<List<string>> rows)
        {
            if (rows.Count == 0)
                return rows;

            var width = rows.Max(r => r.Count);
            while (width > 0 && rows.All(r => r.Count < width || r[width - 1].Length == 0))
                width--;

            return rows.ConvertAll(r => r.Take(width).ToList());
        }

        private static string Clean(string text) => text.Replace(' ', ' ').Trim();

        private static PreconditionException TooManyRows()
            => new(MemberImportErrorCode.MemberImportTooManyRows, [MemberImportPlanner.MaxRows.ToString(CultureInfo.InvariantCulture)], "The file has too many rows.");
    }
}

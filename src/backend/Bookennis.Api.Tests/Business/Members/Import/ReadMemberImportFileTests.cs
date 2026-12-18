using System.Text;
using Bookennis.Api.Business.Members.Import;
using Bookennis.Domain.Exceptions;
using Bookennis.Domain.Members.Import;
using ClosedXML.Excel;
using FluentAssertions;
using Xunit;

namespace Bookennis.Api.Tests.Business.Members.Import;

public class ReadMemberImportFileTests
{
    private static Task<Bookennis.Shared.Controller.Members.ReadMemberImportFileResult> Read(string fileName, byte[] data)
        => new ReadMemberImportFile.Handler().Handle(new ReadMemberImportFile(fileName, data), CancellationToken.None);

    [Fact]
    public async Task Workbook_EverySheet_CellsAsText_DatesAsIso()
    {
        using var workbook = new XLWorkbook();
        var sheet = workbook.AddWorksheet("Mitglieder");
        sheet.Cell(1, 1).Value = "Mitgliederliste 2026";
        sheet.Cell(3, 1).Value = "Vorname";
        sheet.Cell(3, 2).Value = "Geburtsdatum";
        sheet.Cell(3, 3).Value = "PLZ";
        sheet.Cell(4, 1).Value = "Anna";
        sheet.Cell(4, 2).Value = new DateTime(1980, 5, 1);
        sheet.Cell(4, 2).Style.DateFormat.Format = "dd.MM.yyyy";
        sheet.Cell(4, 3).Value = 1010;
        workbook.AddWorksheet("Leer");
        using var stream = new MemoryStream();
        workbook.SaveAs(stream);

        var result = await Read("export.xlsx", stream.ToArray());

        result.Sheets.Should().ContainSingle();
        result.Sheets[0].Name.Should().Be("Mitglieder");
        result.Sheets[0].Rows.Should().BeEquivalentTo(new List<List<string>>
        {
            new() { "Mitgliederliste 2026", "", "" },
            new() { "Vorname", "Geburtsdatum", "PLZ" },
            new() { "Anna", "1980-05-01", "1010" },
        }, o => o.WithStrictOrdering());
    }

    [Fact]
    public async Task Csv_WithSemicolons_AndWindows1252()
    {
        var data = Encoding.Latin1.GetBytes("Vorname;Nachname;E-Mail\nJürgen;Bäcker;j@example.com\n\n;;\nAnna;Berger\n");

        var result = await Read("export.csv", data);

        result.Sheets.Single().Name.Should().Be("export");
        result.Sheets.Single().Rows.Should().BeEquivalentTo(new List<List<string>>
        {
            new() { "Vorname", "Nachname", "E-Mail" },
            new() { "Jürgen", "Bäcker", "j@example.com" },
            new() { "Anna", "Berger", "" },
        }, o => o.WithStrictOrdering());
    }

    [Theory]
    [InlineData("members.xls")]
    [InlineData("members.pdf")]
    [InlineData("members.xlsx")]
    public async Task OtherOrBrokenFiles_AreRefused(string fileName)
    {
        var act = () => Read(fileName, [1, 2, 3]);

        (await act.Should().ThrowAsync<PreconditionException>()).Which.ErrorCode.Should().Be(nameof(MemberImportErrorCode.MemberImportFileInvalid));
    }

    [Fact]
    public async Task TooLargeFile_IsRefused()
    {
        var act = () => Read("members.csv", new byte[ReadMemberImportFile.MaxFileSize + 1]);

        (await act.Should().ThrowAsync<PreconditionException>()).Which.ErrorCode.Should().Be(nameof(MemberImportErrorCode.MemberImportFileTooLarge));
    }

    [Fact]
    public async Task TooManyRows_AreRefused()
    {
        var data = Encoding.UTF8.GetBytes(string.Join('\n', Enumerable.Range(0, ReadMemberImportFile.MaxSheetRows + 2).Select(i => $"Name{i};x")));

        var act = () => Read("members.csv", data);

        (await act.Should().ThrowAsync<PreconditionException>()).Which.ErrorCode.Should().Be(nameof(MemberImportErrorCode.MemberImportTooManyRows));
    }
}

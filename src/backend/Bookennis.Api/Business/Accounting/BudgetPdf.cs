using System.Globalization;
using System.Resources;
using Bookennis.Domain.Accounting;
using Bookennis.Shared.Controller.Accounting;
using Bookennis.Shared.Utils;
using SkiaSharp;
using static Bookennis.Api.Business.Accounting.PdfKit;
using AccountingCategoryKind = Bookennis.Shared.Controller.Accounting.AccountingCategoryKind;

namespace Bookennis.Api.Business.Accounting;

public record BudgetPdfData(
    string ClubName,
    string YearLabel,
    string? PreviousYearLabel,
    BudgetDto Budget,
    IReadOnlyDictionary<int, AccountingCategory> Categories,
    IReadOnlyDictionary<int, string> CostCenters);

/// <summary>
/// The budget of a fiscal year as a PDF in the style of the annual report: planned, actual and the difference per category, next to the year
/// before. Before anything is booked (the budget for the next general meeting) the columns "actual" and "difference" are left out.
/// </summary>
public class BudgetPdf(CultureInfo culture, AccountingRegion region)
{
    private static readonly ResourceManager Resources = new("Bookennis.Api.Resources.Localization.Export.Accounting", typeof(BudgetPdf).Assembly);
    private const float RowHeight = 16;

    private readonly PdfPaper paper = PdfPaper.For(region.IsUnitedStates);
    private readonly RegionalCulture format = region.Culture(culture.TwoLetterISOLanguageName == "de");

    public string FileName(string yearLabel) => $"{T("Budget")} {yearLabel.Replace('/', '-')}.pdf";

    public byte[] Render(BudgetPdfData data)
    {
        using var stream = new MemoryStream();
        // Two passes: the first counts the pages for "page 1 of 2"
        var pageCount = Draw(null, data, 0);
        using (var document = SKDocument.CreatePdf(stream, Metadata($"{T("Budget")} {data.YearLabel}", data.ClubName)))
            Draw(document, data, pageCount);
        return stream.ToArray();
    }

    private string T(string key) => Resources.GetString(key, culture) ?? key;
    private string Money(long cents) => cents < 0 ? "−" + format.Money(-cents) : format.Money(cents);

    private int Draw(SKDocument? document, BudgetPdfData data, int pageCount)
    {
        var budget = data.Budget;
        var right = paper.Right;
        var hasActual = budget.ActualIncomeCents != 0 || budget.ActualExpenseCents != 0;

        // The columns from the right: previous year, difference, actual, planned
        var columns = new List<(string Header, Func<Row, long?> Value, bool Muted)>();
        columns.Add((T("Budget"), r => r.Budget, false));
        if (hasActual)
        {
            columns.Add((T("Actual"), r => r.Actual, false));
            columns.Add((T("Difference"), r => r.Actual - r.Budget, false));
        }
        if (data.PreviousYearLabel is not null)
            columns.Add((data.PreviousYearLabel, r => r.Previous, true));
        const float columnWidth = 82;
        float ColumnRight(int index) => right - (columns.Count - 1 - index) * columnWidth;
        var nameWidth = ColumnRight(0) - columnWidth - Margin - 38;

        using var recorder = document is null ? new SKPictureRecorder() : null;
        SKCanvas canvas = null!;
        var page = 0;
        var y = 0f;

        void Begin()
        {
            page++;
            canvas = document?.BeginPage(paper.Width, paper.Height) ?? recorder!.BeginRecording(new SKRect(0, 0, paper.Width, paper.Height));
            y = Margin + 10;
        }
        void End()
        {
            var footerY = paper.Height - 40;
            Rule(canvas, footerY - 14, Margin, right);
            Text(canvas, $"{data.ClubName} · {T("Budget")} {data.YearLabel}", Margin, footerY, 8, color: Muted);
            if (pageCount > 1)
                Text(canvas, string.Format(CultureInfo.InvariantCulture, T("Page"), page, pageCount), right, footerY, 8, color: Muted, align: SKTextAlign.Right);
            if (document is not null)
                document.EndPage();
            else
                recorder!.EndRecording().Dispose();
        }
        void Header()
        {
            Text(canvas, T("Number"), Margin, y, 8.5f, bold: true, Muted);
            Text(canvas, T("Category"), Margin + 38, y, 8.5f, bold: true, Muted);
            for (var i = 0; i < columns.Count; i++)
                Text(canvas, columns[i].Header, ColumnRight(i), y, 8.5f, bold: true, Muted, SKTextAlign.Right);
            y += 6;
            Rule(canvas, y, Margin, right);
            y += 14;
        }
        void Need(float height)
        {
            if (y + height <= paper.Height - 70)
                return;
            End();
            Begin();
            Header();
        }
        void DrawRow(string number, string name, Row row, bool bold = false, float indent = 0)
        {
            var lines = Wrap(name, nameWidth - indent, 9.5f, bold);
            Need(lines.Count * 12 + 6);
            Text(canvas, number, Margin, y, 9.5f, bold, Muted);
            for (var i = 0; i < columns.Count; i++)
            {
                if (columns[i].Value(row) is { } value)
                    Text(canvas, Money(value), ColumnRight(i), y, 9.5f, bold, columns[i].Muted || indent > 0 ? Muted : Ink, SKTextAlign.Right);
            }
            foreach (var (line, index) in lines.Select((l, i) => (l, i)))
                Text(canvas, line, Margin + 38 + indent, y + index * 12, 9.5f, bold, indent > 0 ? Muted : Ink);
            y += (lines.Count - 1) * 12 + RowHeight;
        }

        Begin();
        Text(canvas, data.ClubName, Margin, y, 16, bold: true, Accent);
        Text(canvas, T("Budget").ToUpper(format), right, y, 20, bold: true, Ink, SKTextAlign.Right);
        y += 22;
        Text(canvas, $"{T("FiscalYear")} {data.YearLabel}", right, y, 10, bold: true, Ink, SKTextAlign.Right);
        y += 34;
        Header();

        foreach (var kind in new[] { AccountingCategoryKind.Income, AccountingCategoryKind.Expense })
        {
            var income = kind == AccountingCategoryKind.Income;
            Need(RowHeight * 3);
            y += 4;
            Text(canvas, T(income ? "Incomes" : "Expenses"), Margin, y, 10.5f, bold: true, Ink);
            y += RowHeight + 2;
            foreach (var row in budget.Categories.Where(c => c.Kind == kind))
            {
                var category = data.Categories[row.CategoryId];
                DrawRow(category.Number ?? "", category.Name, new Row(row.BudgetCents, row.ActualCents, row.PreviousActualCents ?? 0));
                if (row.Lines.Any(l => l.CostCenterId is not null))
                {
                    foreach (var line in row.Lines)
                        DrawRow("", line.CostCenterId is { } id ? data.CostCenters.GetValueOrDefault(id, "") : T("Rest"), new Row(line.BudgetCents, line.ActualCents, null), indent: 12);
                }
            }
            Rule(canvas, y - 10, Margin, right);
            y += 3;
            DrawRow("", T(income ? "TotalIncome" : "TotalExpense"), income
                ? new Row(budget.BudgetIncomeCents, budget.ActualIncomeCents, budget.PreviousIncomeCents ?? 0)
                : new Row(budget.BudgetExpenseCents, budget.ActualExpenseCents, budget.PreviousExpenseCents ?? 0), bold: true);
            y += 6;
        }

        Need(RowHeight * 2);
        Rule(canvas, y - 8, Margin, right, Ink, 1.2f);
        y += 6;
        DrawRow("", T("Result"), new Row(budget.BudgetIncomeCents - budget.BudgetExpenseCents, budget.ActualIncomeCents - budget.ActualExpenseCents,
            (budget.PreviousIncomeCents ?? 0) - (budget.PreviousExpenseCents ?? 0)), bold: true);

        End();
        document?.Close();
        return page;
    }

    private sealed record Row(long Budget, long Actual, long? Previous);
}

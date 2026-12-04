using System.Globalization;
using AlRajhiParser.Core.Classification;
using ClosedXML.Excel;

namespace AlRajhiParser.Core.Export;

/// <summary>
/// Writes the parsed rows to a workbook that mirrors the statement layout: the details cell is
/// split into التصنيف / الوقت / ملاحظة, مدين and دائن are kept as separate positive amounts so they
/// can be summed and charted on their own, القيمة carries the signed movement, the derived الفئة
/// follows and the account number from the statement header closes the row. Every amount cell holds
/// a number: the side a movement does not use is written as 0 instead of staying empty, so a pivot
/// table over the sheet shows 0 rather than '(blank)' and aggregates every row.
/// </summary>
public static class ExcelExporter
{
    private static readonly string[] Headers =
    [
        "التاريخ", "التصنيف", "الوقت", "ملاحظة", "مدين", "دائن", "القيمة", "الرصيد", "الفئة", "المجموعة", "التدفق", "التاجر", "الحساب",
    ];

    // The locale prefix keeps Excel from rewriting the separators when the machine uses Arabic ones
    // (٬ ٫): a rewritten code such as '#٬##0٫00' is read back as literals and displays 10400 as 104.00.
    // One section only: a negative section carries its own '-', which some locales render on top of
    // the sign Excel already adds ('--40920.00'), so negatives are coloured by a conditional format.
    private const string AmountFormat = "[$-409]#,##0.00";
    private const string DateFormat = "yyyy/mm/dd";
    private const string TimeFormat = "hh:mm:ss";

    public static void Write(string path, IReadOnlyList<Transaction> transactions)
    {
        using var workbook = new XLWorkbook();
        var sheet = workbook.AddWorksheet("كشف الحساب");

        // The statement reads right to left; Excel should lay the sheet out the same way.
        sheet.RightToLeft = true;

        // Statements can arrive out of order (or cover overlapping ranges), so the sheet is written
        // oldest first, and same-day rows follow the time of day.
        var ordered = transactions
            .OrderBy(transaction => SortDate(transaction.Date))
            .ThenBy(transaction => SortTime(transaction.Details.Time))
            .ToList();

        for (var column = 0; column < Headers.Length; column++)
        {
            sheet.Cell(1, column + 1).Value = Headers[column];
        }

        var header = sheet.Range(1, 1, 1, Headers.Length);
        header.Style.Font.Bold = true;
        header.Style.Font.FontColor = XLColor.White;
        header.Style.Fill.BackgroundColor = XLColor.FromHtml("#1F4E78");
        header.Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Center;

        for (var index = 0; index < ordered.Count; index++)
        {
            var transaction = ordered[index];
            var row = index + 2;

            WriteDate(sheet.Cell(row, 1), transaction.Date);
            sheet.Cell(row, 2).Value = transaction.Details.Type;
            WriteTime(sheet.Cell(row, 3), transaction.Details.Time);
            sheet.Cell(row, 4).Value = transaction.Details.Note;

            // A movement is either a debit or a credit; the unused side is written as 0 rather than
            // left empty so a pivot table over the sheet sums and displays 0 instead of '(blank)'.
            // القيمة keeps the signed movement for a quick net view.
            sheet.Cell(row, 5).Value = transaction.Amount < 0 ? -transaction.Amount : 0m;
            sheet.Cell(row, 6).Value = transaction.Amount > 0 ? transaction.Amount : 0m;

            sheet.Cell(row, 7).Value = transaction.Amount;
            sheet.Cell(row, 8).Value = transaction.Balance;
            sheet.Cell(row, 9).Value = transaction.Category;
            sheet.Cell(row, 10).Value = transaction.Group;
            sheet.Cell(row, 11).Value = transaction.Flow;
            sheet.Cell(row, 12).Value = transaction.Merchant;
            sheet.Cell(row, 13).Value = transaction.Account;

            sheet.Cell(row, 5).Style.NumberFormat.Format = AmountFormat;
            sheet.Cell(row, 6).Style.NumberFormat.Format = AmountFormat;
            sheet.Cell(row, 7).Style.NumberFormat.Format = AmountFormat;
            sheet.Cell(row, 8).Style.NumberFormat.Format = AmountFormat;
            sheet.Cell(row, 4).Style.Alignment.WrapText = true;
        }

        var lastRow = transactions.Count + 1;
        sheet.Range(1, 1, Math.Max(lastRow, 1), Headers.Length).SetAutoFilter();
        sheet.SheetView.FreezeRows(1);

        if (ordered.Count > 0)
        {
            sheet.Range(2, 5, lastRow, 8).AddConditionalFormat().WhenLessThan(0).Font.FontColor = XLColor.Red;
        }

        sheet.Column(1).Width = 12;
        sheet.Column(2).Width = 34;
        sheet.Column(3).Width = 10;
        sheet.Column(4).Width = 58;
        sheet.Column(5).Width = 13;
        sheet.Column(6).Width = 13;
        sheet.Column(7).Width = 13;
        sheet.Column(8).Width = 14;
        sheet.Column(9).Width = 18;
        sheet.Column(10).Width = 18;
        sheet.Column(11).Width = 13;
        sheet.Column(12).Width = 34;
        sheet.Column(13).Width = 20;

        WriteMonthlyExpenses(workbook, ordered);

        workbook.SaveAs(path);
    }

    /// <summary>
    /// A second sheet with the question the workbook exists for: what was spent each month, by the
    /// bucket the category belongs to. Uncategorized rows are left out - they are not a category -
    /// and their total is written under the matrix so the gap stays visible.
    /// </summary>
    private static void WriteMonthlyExpenses(XLWorkbook workbook, IReadOnlyList<Transaction> ordered)
    {
        var sheet = workbook.AddWorksheet("مصروفات شهرية");
        sheet.RightToLeft = true;

        var expenses = ordered
            .Where(transaction => transaction.Flow == Flows.Expense && transaction.Amount < 0)
            .ToList();

        var months = ordered
            .Select(transaction => Month(transaction.Date))
            .Where(month => month is not null)
            .Select(month => month!)
            .Distinct(StringComparer.Ordinal)
            .OrderBy(month => month, StringComparer.Ordinal)
            .ToList();

        var groups = expenses
            .GroupBy(transaction => transaction.Group, StringComparer.OrdinalIgnoreCase)
            .OrderByDescending(group => group.Sum(transaction => -transaction.Amount))
            .Select(group => group.Key)
            .ToList();

        sheet.Cell(1, 1).Value = "المجموعة";
        for (var column = 0; column < months.Count; column++)
        {
            sheet.Cell(1, column + 2).Value = months[column];
        }

        sheet.Cell(1, months.Count + 2).Value = "الإجمالي";

        for (var row = 0; row < groups.Count; row++)
        {
            var group = groups[row];
            var line = row + 2;
            sheet.Cell(line, 1).Value = group;

            for (var column = 0; column < months.Count; column++)
            {
                var month = months[column];
                var total = expenses
                    .Where(transaction => transaction.Group.Equals(group, StringComparison.OrdinalIgnoreCase)
                                          && Month(transaction.Date) == month)
                    .Sum(transaction => -transaction.Amount);

                sheet.Cell(line, column + 2).Value = total;
            }

            sheet.Cell(line, months.Count + 2).FormulaA1 =
                $"SUM({sheet.Cell(line, 2).Address.ToStringRelative()}:{sheet.Cell(line, months.Count + 1).Address.ToStringRelative()})";
        }

        var totalLine = groups.Count + 2;
        sheet.Cell(totalLine, 1).Value = "الإجمالي";
        for (var column = 0; column < months.Count; column++)
        {
            var month = months[column];
            sheet.Cell(totalLine, column + 2).Value = expenses
                .Where(transaction => Month(transaction.Date) == month)
                .Sum(transaction => -transaction.Amount);
        }

        sheet.Cell(totalLine, months.Count + 2).FormulaA1 =
            $"SUM({sheet.Cell(totalLine, 2).Address.ToStringRelative()}:{sheet.Cell(totalLine, months.Count + 1).Address.ToStringRelative()})";

        var uncategorized = ordered
            .Where(transaction => transaction.Flow == Flows.Uncategorized && transaction.Amount < 0)
            .Sum(transaction => -transaction.Amount);

        sheet.Cell(totalLine + 2, 1).Value = "غير مصنّف (خارج الجدول)";
        sheet.Cell(totalLine + 2, 2).Value = uncategorized;

        var used = sheet.Range(1, 1, Math.Max(totalLine, 2), Math.Max(months.Count + 2, 2));
        used.Style.NumberFormat.Format = AmountFormat;
        used.Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Center;

        var header = sheet.Range(1, 1, 1, months.Count + 2);
        header.Style.Font.Bold = true;
        header.Style.Font.FontColor = XLColor.White;
        header.Style.Fill.BackgroundColor = XLColor.FromHtml("#1F4E78");

        sheet.Range(totalLine, 1, totalLine, months.Count + 2).Style.Font.Bold = true;
        sheet.Range(1, 1, totalLine, 1).Style.Font.Bold = true;
        sheet.Column(1).Width = 26;
        for (var column = 0; column <= months.Count; column++) sheet.Column(column + 2).Width = 12;
        sheet.SheetView.FreezeRows(1);
        sheet.SheetView.FreezeColumns(1);
    }

    private static string? Month(string date)
        => DateTime.TryParseExact(date, "yyyy/MM/dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var parsed)
            ? parsed.ToString("yyyy-MM", CultureInfo.InvariantCulture)
            : null;

    private static void WriteDate(IXLCell cell, string value)
    {
        if (DateTime.TryParseExact(value, "yyyy/MM/dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date))
        {
            cell.Value = date;
            cell.Style.NumberFormat.Format = DateFormat;
            return;
        }

        cell.Value = value;
    }

    // Rows without a usable date sort to the end; rows without a time sort first within their day.
    private static DateTime SortDate(string value)
        => DateTime.TryParseExact(value, "yyyy/MM/dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date)
            ? date
            : DateTime.MaxValue;

    private static TimeSpan SortTime(string value)
        => TimeSpan.TryParse(value, CultureInfo.InvariantCulture, out var time) ? time : TimeSpan.Zero;

    private static void WriteTime(IXLCell cell, string value)
    {
        if (TimeSpan.TryParse(value, CultureInfo.InvariantCulture, out var time))
        {
            cell.Value = time;
            cell.Style.NumberFormat.Format = TimeFormat;
            return;
        }

        cell.Value = value;
    }
}

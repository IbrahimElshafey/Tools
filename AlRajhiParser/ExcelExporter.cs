using System.Globalization;
using ClosedXML.Excel;

namespace AlRajhiParser;

/// <summary>
/// Writes the parsed rows to a workbook that mirrors the statement layout: the details cell is
/// split into التصنيف / الوقت / ملاحظة, مدين and دائن are kept as separate positive amounts so they
/// can be summed and charted on their own, القيمة carries the signed movement, the derived الفئة
/// follows and the account number from the statement header closes the row.
/// </summary>
internal static class ExcelExporter
{
    private static readonly string[] Headers =
    [
        "التاريخ", "التصنيف", "الوقت", "ملاحظة", "مدين", "دائن", "القيمة", "الرصيد", "الفئة", "الحساب",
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

            // A movement is either a debit or a credit; the other cell stays empty so SUM, AVERAGE and
            // charts only see real values. القيمة keeps the signed movement for a quick net view.
            if (transaction.Amount < 0) sheet.Cell(row, 5).Value = -transaction.Amount;
            if (transaction.Amount > 0) sheet.Cell(row, 6).Value = transaction.Amount;

            sheet.Cell(row, 7).Value = transaction.Amount;
            sheet.Cell(row, 8).Value = transaction.Balance;
            sheet.Cell(row, 9).Value = transaction.Category;
            sheet.Cell(row, 10).Value = transaction.Account;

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
        sheet.Column(10).Width = 20;

        workbook.SaveAs(path);
    }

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

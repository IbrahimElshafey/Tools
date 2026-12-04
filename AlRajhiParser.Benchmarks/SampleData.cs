using System.Globalization;
using AlRajhiParser.Core;
using AlRajhiParser.Core.Classification;
using AlRajhiParser.Core.Text;

namespace AlRajhiParser.Benchmarks;

/// <summary>
/// Rows the benchmarks share. They are built once per benchmark run, outside the measured delegate,
/// so a benchmark measures the work and not the fixture.
/// </summary>
internal static class SampleData
{
    public const int UpsertRows = 10_000;

    public const int ReportRows = 100_000;

    /// <summary>Parsed statements and the category file ship next to the benchmarks.</summary>
    public static string Folder => AppContext.BaseDirectory;

    public static string Pdf => Path.Combine(Folder, "smaple.pdf");

    public static string Config => Path.Combine(Folder, CategoryClassifier.FileName);

    public static CategoryClassifier Classifier() => CategoryClassifier.Load(Config);

    /// <summary>The categories the statement's own rules produce, so the fixture is realistic.</summary>
    private static readonly string[] Categories =
        ["مصروفات آخرى", "دخول آخرى", "بقالة", "مطاعم", "محروقات", "تحويلات داخلية", "صيانة"];

    public static List<Transaction> Transactions(int count)
    {
        var rows = new List<Transaction>(count);
        var day = new DateTime(2021, 2, 14, 0, 0, 0, DateTimeKind.Unspecified);
        var balance = 20_000m;

        for (var i = 0; i < count; i++)
        {
            var amount = i % 9 == 0 ? 5_000m : -(10m + (i % 500));
            balance += amount;

            var category = Categories[i % Categories.Length];
            rows.Add(new Transaction(
                day.AddDays(i % 1_500).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                $"شراء عبر نقاط البيع | MERCHANT {i % 250} | Ref {i}",
                amount,
                new CategoryMatch(category, category, amount > 0 ? Flows.Income : Flows.Expense),
                $"MERCHANT {i % 250}",
                balance,
                new TransactionDetails("شراء عبر نقاط البيع", "12:00", $"Ref {i}"),
                "1234567890123"));
        }

        return rows;
    }

    /// <summary>The same fixture as it comes back out of the database.</summary>
    public static List<StoredTransaction> StoredTransactions(int count)
        => Transactions(count)
            .Select((row, index) => new StoredTransaction(
                index + 1,
                row.Account,
                row.Date,
                row.Details.Time,
                row.Details.Type,
                row.Details.Note,
                row.Description,
                row.Amount,
                row.Balance,
                row.Category,
                row.Group,
                row.Flow,
                row.Merchant))
            .ToList();
}

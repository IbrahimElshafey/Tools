using System.Globalization;
using System.IO;
using AlRajhiParser.Core;
using AlRajhiParser.Core.Classification;
using AlRajhiParser.Core.Reports;
using AlRajhiParser.Tests.Support;

namespace AlRajhiParser.Tests;

/// <summary>
/// Every figure the report draws comes from here, so these are the numbers a user checks against the
/// statement. Rows are dated the way the database stores them (ISO), which is what the builder reads.
/// </summary>
[TestClass]
public sealed class ReportModelTests
{
    private static readonly FakeClassifier Classifier = new();

    private static ReportModel Build(params StoredTransaction[] rows)
        => new ReportModelBuilder(Path.Combine(Path.GetTempPath(), "report.db")).Build(rows, Classifier);

    private static StoredTransaction Expense(
        long id,
        string date,
        decimal amount,
        decimal balance,
        string category = "بقالة",
        string group = "بقالة",
        string merchant = "OTHaim",
        string account = "A1")
        => Movements.Stored(id, Movements.Create(
            date: date, amount: amount, balance: balance, category: category, group: group, merchant: merchant, account: account));

    private static StoredTransaction Income(long id, string date, decimal amount, decimal balance)
        => Movements.Stored(id, Movements.Create(
            date: date, amount: amount, balance: balance, category: "راتب", group: "دخل", flow: Flows.Income, account: "A1"));

    [TestMethod]
    public void AnEmptyDatabaseHasNoReport()
        => Assert.ThrowsExactly<InvalidOperationException>(() => Build());

    [TestMethod]
    public void TotalsWhatWentOutAndWhatCameIn()
    {
        var model = Build(
            Income(1, "2026-01-01", 1_000m, 1_000m),
            Expense(2, "2026-01-02", -100m, 900m));

        Assert.AreEqual(
            "100.00|1000.00|900.00",
            $"{TestData.Money(model.Totals.Spent)}|{TestData.Money(model.Totals.Earned)}|{TestData.Money(model.Totals.Net)}");
    }

    [TestMethod]
    public void CountsTheMonthsItCovers()
    {
        var model = Build(
            Expense(1, "2026-01-02", -100m, 900m),
            Expense(2, "2026-02-02", -100m, 800m),
            Expense(3, "2026-02-03", -50m, 750m));

        Assert.AreEqual(
            "2|2026-01|2026-02",
            $"{model.Totals.Months}|{string.Join('|', model.ExpensesByMonth.Select(month => month.Month))}");
    }

    [TestMethod]
    public void PutsTheBiggestGroupFirst()
    {
        var model = Build(
            Expense(1, "2026-01-02", -100m, 900m, category: "بقالة", group: "بقالة"),
            Expense(2, "2026-01-03", -300m, 600m, category: "مطاعم ومقاهي", group: "مطاعم ومقاهي"));

        Assert.AreEqual("مطاعم ومقاهي|300.00", $"{model.Groups[0].Label}|{TestData.Money(model.Groups[0].Total)}");
    }

    [TestMethod]
    public void SortsTheFlowsByWhatWentOut()
    {
        var model = Build(
            Income(1, "2026-01-01", 1_000m, 1_000m),
            Expense(2, "2026-01-02", -100m, 900m));

        Assert.AreEqual("Expense|Income", string.Join('|', model.Flows.Select(flow => flow.Flow)));
    }

    [TestMethod]
    public void KeepsTheRowsThatStillNeedAName()
    {
        var model = Build(
            Expense(1, "2026-01-02", -95m, 905m, category: FakeClassifier.ReviewCategory, group: "مشتريات"));

        Assert.AreEqual(
            $"1|-95.00|{FakeClassifier.ReviewCategory}|OTHaim",
            $"{model.Worklist.ReviewCount}|{TestData.Money(model.Worklist.ReviewAmount)}|"
            + $"{model.Worklist.Items[0].Category}|{model.Worklist.Items[0].Merchant}");
    }

    [TestMethod]
    public void ReconcilesEachAccountAgainstItsMovements()
    {
        var model = Build(
            Expense(1, "2026-01-02", -100m, 900m),
            Expense(2, "2026-01-03", -200m, 700m));

        var account = model.Reconciliation.Single();

        Assert.AreEqual(
            "A1|2|1000.00|700.00|-300.00|0.00",
            $"{account.Account}|{account.Rows}|{TestData.Money(account.Opening)}|{TestData.Money(account.Closing)}|"
            + $"{TestData.Money(account.Movements)}|{TestData.Money(account.Gap)}");
    }

    [TestMethod]
    public void ReportsAGapWhenTheBalancesDoNotFollowFromTheMovements()
    {
        var model = Build(
            Expense(1, "2026-01-02", -100m, 900m),
            Expense(2, "2026-01-03", -200m, 600m));

        Assert.AreEqual("100.00", TestData.Money(model.Reconciliation.Single().Gap));
    }

    [TestMethod]
    public void SummarisesEachYear()
    {
        var model = Build(
            Expense(1, "2025-12-31", -100m, 900m),
            Expense(2, "2026-01-02", -300m, 600m));

        Assert.AreEqual(
            "2025|100.00|2026|300.00",
            string.Join('|', model.Years.SelectMany(year => new[] { year.Year, TestData.Money(year.Expenses) })));
    }

    [TestMethod]
    public void KeepsTheMatrixToTheLastTwelveMonths()
    {
        var rows = Enumerable.Range(0, 15)
            .Select(month => Expense(month, new DateTime(2025, 1, 1).AddMonths(month).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), -100m, 1_000m - (100m * month)))
            .ToArray();

        var model = Build(rows);

        Assert.AreEqual(12, model.Monthly.Months.Count);
        Assert.AreEqual("2025-04", model.Monthly.Months[0]);
    }

    [TestMethod]
    public void SaysWhereTheReportCameFrom()
    {
        var model = Build(Expense(1, "2026-01-02", -100m, 900m));

        Assert.AreEqual(
            "2026-01-02|2026-01-02|1|1",
            $"{model.Header.From}|{model.Header.To}|{model.Header.Accounts}|{model.Header.RowCount}");
    }
}

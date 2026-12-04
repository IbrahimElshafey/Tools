using System.Diagnostics;
using System.Globalization;
using System.IO;
using AlRajhiParser.App.ViewModels;
using AlRajhiParser.Core;
using AlRajhiParser.Core.Classification;
using AlRajhiParser.Core.Reports;
using AlRajhiParser.Core.Services;
using AlRajhiParser.Core.Storage;
using AlRajhiParser.Tests.Support;

namespace AlRajhiParser.Tests;

/// <summary>
/// The budgets in _dev-plan/06 with the 2x tolerance the plan asks for, so a shared runner does not
/// fail the build. They are excluded from the default run: <c>--filter TestCategory!=Performance</c>.
/// </summary>
[TestClass]
[TestCategory("Performance")]
public sealed class PerformanceTests
{
    /// <summary>Parse one statement PDF (budget 1.5 s).</summary>
    private static readonly TimeSpan ParseBudget = TimeSpan.FromSeconds(3);

    /// <summary>Upsert 10,000 rows (budget 2 s).</summary>
    private static readonly TimeSpan StoreBudget = TimeSpan.FromSeconds(4);

    /// <summary>Build the report model over 100,000 rows (budget 300 ms).</summary>
    private static readonly TimeSpan ModelBudget = TimeSpan.FromMilliseconds(600);

    /// <summary>Flip a page of the rows grid (budget 50 ms, one frame).</summary>
    private static readonly TimeSpan FrameBudget = TimeSpan.FromMilliseconds(100);

    [TestMethod]
    public void ParsingOneStatementStaysWithinTheBudget()
    {
        var parser = new StatementParser(new PdfStatementReader(), CategoryClassifier.Load(TestData.SampleConfig));

        var elapsed = Measure(() => parser.Parse([TestData.SamplePdf], new ParseOptions()));

        Assert.IsTrue(elapsed < ParseBudget, $"parsing took {elapsed.TotalMilliseconds:0} ms, budget {ParseBudget.TotalMilliseconds:0} ms");
    }

    [TestMethod]
    public async Task UpsertingTenThousandRowsStaysWithinTheBudget()
    {
        using var folder = new TempFolder();
        var rows = Enumerable.Range(0, 10_000).Select(index => Sample(index)).ToList();

        var stopwatch = Stopwatch.StartNew();
        var result = await new SqliteStatementStore().SaveAsync(folder.Combine("rows.db"), rows, CancellationToken.None);
        stopwatch.Stop();

        Assert.AreEqual(10_000, result.Inserted);
        Assert.IsTrue(stopwatch.Elapsed < StoreBudget, $"the upsert took {stopwatch.Elapsed.TotalMilliseconds:0} ms, budget {StoreBudget.TotalMilliseconds:0} ms");
    }

    [TestMethod]
    public void BuildingTheReportOverOneHundredThousandRowsStaysWithinTheBudget()
    {
        using var folder = new TempFolder();
        var classifier = new FakeClassifier();
        var builder = new ReportModelBuilder(folder.Combine("rows.db"));
        var rows = Enumerable.Range(0, 100_000).Select(index => Stored(index)).ToList();

        var elapsed = Measure(() => builder.Build(rows, classifier));

        Assert.IsTrue(elapsed < ModelBudget, $"building took {elapsed.TotalMilliseconds:0} ms, budget {ModelBudget.TotalMilliseconds:0} ms");
    }

    /// <summary>
    /// The rows page binds one page of 200 rows, so a jump across 100,000 rows is a slice, not a scroll
    /// (budget 50 ms per frame).
    /// </summary>
    [TestMethod]
    public void PagingOneHundredThousandRowsStaysWithinTheFrameBudget()
    {
        var page = new RowsPageViewModel(new FakeClipboardService());
        page.ApplyRows([.. Enumerable.Range(0, 100_000).Select(index => Stored(index))]);

        var elapsed = Measure(() =>
        {
            page.LastCommand.Execute(null);
            page.FirstCommand.Execute(null);
        });

        Assert.AreEqual(500, page.PageCount);
        Assert.AreEqual(RowsPageViewModel.PageSize, page.VisibleRows.Count);
        Assert.IsTrue(elapsed < FrameBudget, $"two page flips took {elapsed.TotalMilliseconds:0} ms, budget {FrameBudget.TotalMilliseconds:0} ms");
    }

    private static TimeSpan Measure(Action action)
    {
        var stopwatch = Stopwatch.StartNew();
        action();
        stopwatch.Stop();
        return stopwatch.Elapsed;
    }

    /// <summary>Rows that spread over three years and two accounts, so no index or month is empty.</summary>
    private static Transaction Sample(int index)
        => Movements.Create(
            date: new DateTime(2023, 1, 1).AddDays(index % 1_000).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            amount: index % 9 == 0 ? 5_000m : -(10m + (index % 500)),
            balance: 1_000_000m - index,
            account: index % 2 == 0 ? "A1" : "A2",
            time: $"{index % 24:00}:{index % 60:00}:00",
            note: $"Ref {index}");

    private static StoredTransaction Stored(int index) => Movements.Stored(index + 1, Sample(index));
}

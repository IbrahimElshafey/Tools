using System.IO;
using AlRajhiParser.App.Services;
using AlRajhiParser.App.ViewModels;
using AlRajhiParser.Core;
using AlRajhiParser.Core.Classification;
using AlRajhiParser.Core.Reports;
using AlRajhiParser.Tests.Support;
using OxyPlot.Series;

namespace AlRajhiParser.Tests;

/// <summary>
/// The work list: the chart that shows where the unnamed money went, and the prompt that turns a picked
/// row into a rule.
/// </summary>
[TestClass]
public sealed class WorklistPageTests
{
    private static readonly CategoryDefinition Groceries = new("بقالة", "بقالة", Flows.Expense);

    private static ReportModel Build(params StoredTransaction[] rows)
        => new ReportModelBuilder(Path.Combine(Path.GetTempPath(), "worklist.db")).Build(rows, new FakeClassifier());

    /// <summary>A debit no rule named, which is the row the page offers to categorise.</summary>
    private static StoredTransaction Unnamed(long id, string merchant, decimal amount = -95m, int day = 2)
        => Movements.Stored(id, Movements.Create(
            date: $"2026-01-{day:00}",
            amount: amount,
            balance: 900m,
            category: "مصروفات آخرى",
            group: "أخرى",
            flow: Flows.Uncategorized,
            merchant: merchant));

    private static WorklistPageViewModel Page(FakeDialogService dialogs)
        => new(new FakeClipboardService(), dialogs) { Categories = [Groceries] };

    private static async Task WaitUntilAsync(Func<bool> condition)
    {
        var deadline = DateTime.UtcNow.AddSeconds(5);
        while (!condition())
        {
            if (DateTime.UtcNow > deadline)
            {
                Assert.Fail("The expected state did not arrive within five seconds.");
            }

            await Task.Delay(20);
        }
    }

    [TestMethod]
    public void ThePageIsCalledUncategorized()
        => Assert.AreEqual("غير مصنف", Page(new FakeDialogService()).Title);

    [TestMethod]
    public void TheChartDrawsTheMoneyThatMoved()
    {
        var page = Page(new FakeDialogService());

        page.Apply(Build(Unnamed(1, "UNKNOWN SHOP"), Unnamed(2, "OTHER SHOP", -50m, day: 3)));

        var series = page.WorkChart!.Series.OfType<BarSeries>().Single();

        Assert.AreEqual(2, series.Items.Count);
        Assert.IsTrue(
            series.Items.All(item => item.Value > 0),
            "a debit is stored as a negative amount, and the value axis starts at zero, so the bar must still have a size");
    }

    [TestMethod]
    public void SelectingAnUncategorizedRowAsksForACategoryAndRaisesTheRequest()
    {
        var dialogs = new FakeDialogService
        {
            Category = (pattern, options) => new CategoryPick(options[0].Name, pattern),
        };
        var page = Page(dialogs);
        page.Apply(Build(Unnamed(1, "UNKNOWN SHOP")));
        CategorizeRequest? raised = null;
        page.Categorize += (_, request) => raised = request;

        page.SelectedRow = page.WorkRows.Single();

        Assert.IsNotNull(raised);
        Assert.AreEqual("بقالة", raised.Pick.Category);
        Assert.AreEqual("UNKNOWN SHOP", raised.Pick.Pattern);
        StringAssert.Contains(dialogs.LastCategoryDetail, "UNKNOWN SHOP");
    }

    [TestMethod]
    public void TheCategorizeCommandAsksAgainForTheRowThatIsAlreadySelected()
    {
        var asked = 0;
        var dialogs = new FakeDialogService
        {
            Category = (pattern, options) => { asked++; return new CategoryPick(options[0].Name, pattern); },
        };
        var page = Page(dialogs);
        page.Apply(Build(Unnamed(1, "UNKNOWN SHOP")));

        page.SelectedRow = page.WorkRows.Single();
        page.CategorizeSelectedCommand.Execute(null);

        Assert.AreEqual(2, asked);
        Assert.IsNotNull(page.SelectedRow, "the row stays selected so a double-click can still open its movements");
    }

    [TestMethod]
    public void SelectingARowThatOnlyNeedsAReviewAlsoAsksForACategory()
    {
        var dialogs = new FakeDialogService
        {
            Category = (pattern, options) => new CategoryPick(options[0].Name, pattern),
        };
        var page = Page(dialogs);
        page.Apply(Build(Movements.Stored(1, Movements.Create(
            amount: -95m,
            category: FakeClassifier.ReviewCategory,
            group: "مشتريات",
            merchant: "REVIEW SHOP"))));

        CategorizeRequest? raised = null;
        page.Categorize += (_, request) => raised = request;

        page.SelectedRow = page.WorkRows.Single();

        Assert.IsNotNull(raised, "a row under review is one of the rows this page exists to name");
        Assert.AreEqual("REVIEW SHOP", raised.Pick.Pattern);
    }

    [TestMethod]
    public void OffersOnlyTheCategoriesOfTheSameSideAsTheRow()
    {
        IReadOnlyList<CategoryDefinition> offered = [];
        var dialogs = new FakeDialogService
        {
            Category = (_, options) =>
            {
                offered = options;
                return null;
            },
        };
        var page = new WorklistPageViewModel(new FakeClipboardService(), dialogs)
        {
            Categories = [Groceries, new CategoryDefinition("راتب", "دخل", Flows.Income)],
        };
        page.Apply(Build(Unnamed(1, "UNKNOWN SHOP")));

        page.SelectedRow = page.WorkRows.Single();

        Assert.AreEqual(
            "بقالة",
            offered.Single().Name,
            "a spending row may not be filed under an income category, because the rule copies its flow");
    }

    [TestMethod]
    public async Task NamingAMerchantWritesTheRuleAndReclassifies()
    {
        using var folder = new TempFolder();
        using var settings = new SettingsService(folder.Combine("settings.json"), TimeSpan.FromMilliseconds(10));
        settings.Current.CategoryPath = TestRules.Write(folder);
        settings.Current.DatabasePath = folder.Touch("statements.db");

        var rows = new[] { Unnamed(1, "UNKNOWN SHOP") };
        var store = new FakeStatementStore { Rows = rows };
        var model = Build(rows[0]);
        var models = new FakeReportModelFactory { Build = (_, kept) => new ReportBuild(model, kept) };
        var dialogs = new FakeDialogService
        {
            Category = (pattern, options) => new CategoryPick(options[0].Name, pattern),
        };

        using var shell = new ShellViewModel(
            settings,
            dialogs,
            new ClassifierService(),
            store,
            new FakeParserFactory(parser: null),
            models,
            new FakeRenderer(),
            new FakeClipboardService());

        await shell.InitializeAsync();
        await WaitUntilAsync(() => shell.HasContent);
        Assert.AreEqual(1, shell.RuleCount);

        shell.Worklist.SelectedRow = shell.Worklist.WorkRows.Single();

        await WaitUntilAsync(() => shell.RuleCount == 2);
        StringAssert.Contains(File.ReadAllText(settings.Current.CategoryPath), "UNKNOWN SHOP");
        StringAssert.Contains(shell.StatusText, "بقالة");
    }
}

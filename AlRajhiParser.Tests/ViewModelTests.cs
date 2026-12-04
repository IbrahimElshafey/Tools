using AlRajhiParser.App.Services;
using AlRajhiParser.App.ViewModels;
using AlRajhiParser.Core;
using AlRajhiParser.Core.Reports;
using AlRajhiParser.Tests.Support;

namespace AlRajhiParser.Tests;

/// <summary>
/// The window's view models without a window: the import state machine, the cancel and auto-save paths,
/// the paged rows grid, and the shell's filter and drill-down plumbing. Every external seam is a fake,
/// so nothing here opens a database, reads a PDF or shows a dialog.
/// </summary>
[TestClass]
public sealed class ViewModelTests
{
    private static SettingsService Settings(TempFolder folder)
        => new(folder.Combine("settings.json"), TimeSpan.FromMilliseconds(10));

    private static string Pdf(TempFolder folder, string name = "statement.pdf")
        => folder.Write(name, "%PDF-1.4\n%not a real statement\n");

    private static ImportViewModel CreateImport(
        SettingsService settings,
        IStatementParser? parser,
        IStatementStore? store = null)
        => new(
            new FakeParserFactory(parser),
            store ?? new FakeStatementStore(),
            new FakeDialogService(),
            settings);

    private static ShellViewModel CreateShell(
        TempFolder folder,
        SettingsService settings,
        FakeStatementStore store,
        FakeReportModelFactory models,
        bool withRules = true)
    {
        settings.Current.CategoryPath = withRules
            ? TestRules.Write(folder)
            : folder.Combine("no-rules-here.json");
        settings.Current.DatabasePath = folder.Touch("statements.db");

        return new ShellViewModel(
            settings,
            new FakeDialogService(),
            new ClassifierService(),
            store,
            new FakeParserFactory(parser: null),
            models,
            new FakeRenderer(),
            new FakeClipboardService());
    }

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
    public void SettingsRoundTripAnUnsetWindowPosition()
    {
        using var folder = new TempFolder();
        using (var settings = Settings(folder))
        {
            Assert.IsTrue(double.IsNaN(settings.Current.Window.Left));
            settings.Flush();
        }

        using var reloaded = Settings(folder);

        Assert.IsTrue(double.IsNaN(reloaded.Current.Window.Left));
        Assert.AreEqual(1280d, reloaded.Current.Window.Width);
    }

    [TestMethod]
    public void AddPathsIgnoresAnythingThatIsNotAPdf()
    {
        using var folder = new TempFolder();
        using var settings = Settings(folder);
        using var import = CreateImport(settings, FakeParser.Returning());

        var added = import.AddPaths([folder.Write("notes.txt", "hello")]);

        Assert.AreEqual(0, added);
        Assert.AreEqual(0, import.Files.Count);
        Assert.AreEqual(ImportState.Idle, import.State);
    }

    [TestMethod]
    public void AddPathsQueuesAPdfOnce()
    {
        using var folder = new TempFolder();
        using var settings = Settings(folder);
        using var import = CreateImport(settings, FakeParser.Returning());
        var path = Pdf(folder);

        var first = import.AddPaths([path]);
        var second = import.AddPaths([path]);

        Assert.AreEqual(1, first);
        Assert.AreEqual(0, second);
        Assert.AreEqual(ImportState.Queued, import.State);
        Assert.AreEqual(FileStatus.Queued, import.Files.Single().Status);
    }

    [TestMethod]
    public void AddPathsReportsARenamedTextFileInsteadOfFailing()
    {
        using var folder = new TempFolder();
        using var settings = Settings(folder);
        using var import = CreateImport(settings, FakeParser.Returning());

        import.AddPaths([folder.Write("renamed.pdf", "this is not a statement")]);

        var item = import.Files.Single();
        Assert.AreEqual(FileStatus.Failed, item.Status);
        StringAssert.Contains(item.Message, "PDF");
    }

    [TestMethod]
    public async Task ParsingWithoutRulesFailsWithAnExplanation()
    {
        using var folder = new TempFolder();
        using var settings = Settings(folder);
        using var import = CreateImport(settings, parser: null);
        import.AddPaths([Pdf(folder)]);

        await import.ParseCommand.ExecuteAsync(null);

        Assert.AreEqual(ImportState.Failed, import.State);
        StringAssert.Contains(import.ErrorMessage, "ملف التصنيف");
    }

    [TestMethod]
    public async Task ParsingKeepsTheRowsUntilSaveIsPressed()
    {
        using var folder = new TempFolder();
        using var settings = Settings(folder);
        var store = new FakeStatementStore();
        using var import = CreateImport(
            settings,
            FakeParser.Returning(Movements.Create(), Movements.Create(time: "10:05:00")),
            store);

        import.DatabasePath = folder.Combine("statements.db");
        import.AddPaths([Pdf(folder)]);
        Assert.IsFalse(import.SaveCommand.CanExecute(null));

        await import.ParseCommand.ExecuteAsync(null);

        Assert.AreEqual(ImportState.ReadyToSave, import.State);
        Assert.AreEqual(2, import.PendingRowCount);
        Assert.AreEqual(FileStatus.Parsed, import.Files.Single().Status);
        Assert.AreEqual(0, store.SaveCount);
        Assert.IsTrue(import.SaveCommand.CanExecute(null));
    }

    [TestMethod]
    public async Task SavingWritesTheParsedRowsOnceAndAnnouncesIt()
    {
        using var folder = new TempFolder();
        using var settings = Settings(folder);
        var store = new FakeStatementStore();
        using var import = CreateImport(
            settings,
            FakeParser.Returning(Movements.Create(), Movements.Create(time: "10:05:00")),
            store);

        var saved = 0;
        import.Saved += (_, _) => saved++;
        import.DatabasePath = folder.Combine("statements.db");
        import.AddPaths([Pdf(folder)]);
        await import.ParseCommand.ExecuteAsync(null);

        await import.SaveCommand.ExecuteAsync(null);

        Assert.AreEqual(ImportState.Done, import.State);
        Assert.AreEqual(1, store.SaveCount);
        Assert.AreEqual(1, saved);
        Assert.AreEqual(2, store.SavedRows.Count);
        Assert.AreEqual(0, import.PendingRowCount);
    }

    [TestMethod]
    public async Task AutoSaveWritesWithoutWaitingForTheButton()
    {
        using var folder = new TempFolder();
        using var settings = Settings(folder);
        settings.Current.AutoSave = true;
        var store = new FakeStatementStore();
        using var import = CreateImport(settings, FakeParser.Returning(Movements.Create()), store);

        import.DatabasePath = folder.Combine("statements.db");
        import.AddPaths([Pdf(folder)]);
        await import.ParseCommand.ExecuteAsync(null);

        Assert.AreEqual(ImportState.Done, import.State);
        Assert.AreEqual(1, store.SaveCount);
        Assert.AreEqual(1, store.SavedRows.Count);
    }

    [TestMethod]
    public async Task CancellingAParseLeavesTheDatabaseUntouched()
    {
        using var folder = new TempFolder();
        using var settings = Settings(folder);
        var store = new FakeStatementStore();
        using var import = CreateImport(settings, FakeParser.Blocking(TimeSpan.FromSeconds(10)), store);

        import.DatabasePath = folder.Combine("statements.db");
        import.AddPaths([Pdf(folder)]);

        var run = import.ParseCommand.ExecuteAsync(null);
        import.ParseCancelCommand.Execute(null);
        await run;

        Assert.AreEqual(ImportState.Cancelled, import.State);
        Assert.AreEqual(0, store.SaveCount);
        Assert.AreEqual(0, import.PendingRowCount);
        Assert.AreEqual(FileStatus.Queued, import.Files.Single().Status);
    }

    [TestMethod]
    public async Task ClearingAfterAParseReturnsToIdle()
    {
        using var folder = new TempFolder();
        using var settings = Settings(folder);
        using var import = CreateImport(settings, FakeParser.Returning(Movements.Create()));
        import.DatabasePath = folder.Combine("statements.db");
        import.AddPaths([Pdf(folder)]);
        await import.ParseCommand.ExecuteAsync(null);

        import.ClearCommand.Execute(null);

        Assert.AreEqual(ImportState.Idle, import.State);
        Assert.AreEqual(0, import.Files.Count);
        Assert.AreEqual(0, import.PendingRowCount);
        Assert.AreEqual(0, import.Warnings.Count);
    }

    [TestMethod]
    public void TheRowsPageBindsOnePageAtATime()
    {
        var page = new RowsPageViewModel(new FakeClipboardService());
        var rows = Enumerable.Range(0, 450).Select(index => Movements.Stored(index, Movements.Create())).ToList();

        page.ApplyRows(rows);

        Assert.AreEqual(RowsPageViewModel.PageSize, page.VisibleRows.Count);
        Assert.AreEqual(3, page.PageCount);
        Assert.AreEqual("1–200 من 450", page.PageText);
        Assert.IsFalse(page.CanGoBack);

        page.NextCommand.Execute(null);
        Assert.AreEqual(1, page.PageIndex);
        Assert.AreEqual("201–400 من 450", page.PageText);
        Assert.IsTrue(page.CanGoBack);

        page.LastCommand.Execute(null);
        Assert.AreEqual(2, page.PageIndex);
        Assert.AreEqual(50, page.VisibleRows.Count);
        Assert.IsFalse(page.CanGoForward);
        Assert.IsFalse(page.LastCommand.CanExecute(null));
    }

    [TestMethod]
    public void CopyingTheRowsPageWritesTabSeparatedText()
    {
        var clipboard = new FakeClipboardService();
        var page = new RowsPageViewModel(clipboard);
        page.ApplyRows([Movements.Stored(1, Movements.Create(merchant: "AL-OTHAIM MARKETS COMP"))]);

        page.CopyRowsCommand.Execute(null);

        StringAssert.StartsWith(clipboard.Text, "Account\tDate\tTime\tType\tNote\tDescription");
        StringAssert.Contains(clipboard.Text, "AL-OTHAIM MARKETS COMP");
    }

    [TestMethod]
    public void TheRowDetailCopiesTheDescriptionAndTheMerchant()
    {
        var clipboard = new FakeClipboardService();
        var page = new RowsPageViewModel(clipboard);
        var row = Movements.Stored(1, Movements.Create(merchant: "GREENIA COMPANY"));
        page.ApplyRows([row]);
        Assert.IsFalse(page.HasSelection);
        Assert.IsFalse(page.CopyMerchantCommand.CanExecute(null));

        page.Selected = row;

        Assert.IsTrue(page.HasSelection);
        page.CopyMerchantCommand.Execute(null);
        Assert.AreEqual("GREENIA COMPANY", clipboard.Text);

        page.CopyDescriptionCommand.Execute(null);
        Assert.AreEqual(row.Description, clipboard.Text);
    }

    [TestMethod]
    public async Task DrillingFromAPageNarrowsTheFilterAndOpensTheRows()
    {
        using var folder = new TempFolder();
        using var settings = Settings(folder);
        var store = new FakeStatementStore
        {
            Rows =
            [
                Movements.Stored(1, Movements.Create()),
                Movements.Stored(2, Movements.Create(date: "2026-03-04", time: "11:00:00")),
            ],
        };
        var models = new FakeReportModelFactory();
        using var shell = CreateShell(folder, settings, store, models);
        await shell.InitializeAsync();
        Assert.AreEqual("لا توجد مرشحات", shell.FilterSummary);

        shell.Monthly.SelectedRow = new MonthRow("2026-03", 100m, 1m);
        shell.Monthly.DrillRowCommand.Execute(null);

        Assert.AreEqual("rows", shell.SelectedNavigation?.Key);
        Assert.IsTrue(shell.BackCommand.CanExecute(null));
        await WaitUntilAsync(() => shell.FilterSummary == "2026-03-01 → 2026-03-31");
        Assert.AreEqual("2026-03-01 → 2026-03-31", shell.FilterSummary);
    }

    [TestMethod]
    public async Task GoingBackRestoresTheFilterTheDrillCameFrom()
    {
        using var folder = new TempFolder();
        using var settings = Settings(folder);
        var store = new FakeStatementStore { Rows = [Movements.Stored(1, Movements.Create())] };
        using var shell = CreateShell(folder, settings, store, new FakeReportModelFactory());
        await shell.InitializeAsync();

        shell.Monthly.SelectedRow = new MonthRow("2026-03", 100m, 1m);
        shell.Monthly.DrillRowCommand.Execute(null);
        await WaitUntilAsync(() => shell.FilterSummary != "لا توجد مرشحات");

        shell.BackCommand.Execute(null);

        await WaitUntilAsync(() => shell.FilterSummary == "لا توجد مرشحات");
        Assert.AreEqual("لا توجد مرشحات", shell.FilterSummary);
        Assert.IsFalse(shell.BackCommand.CanExecute(null));
    }

    [TestMethod]
    public async Task TypingInTheFilterBarRebuildsTheModelOnce()
    {
        using var folder = new TempFolder();
        using var settings = Settings(folder);
        var store = new FakeStatementStore { Rows = [Movements.Stored(1, Movements.Create())] };
        var models = new FakeReportModelFactory();
        using var shell = CreateShell(folder, settings, store, models);
        await shell.InitializeAsync();
        var builds = models.BuildCount;

        shell.FilterSearch = "o";
        shell.FilterSearch = "ot";
        shell.FilterSearch = "oth";

        await WaitUntilAsync(() => models.BuildCount > builds);
        Assert.AreEqual(builds + 1, models.BuildCount);
        StringAssert.Contains(shell.FilterSummary, "oth");
    }

    [TestMethod]
    public async Task AMissingRulesFileShowsTheRulesEmptyState()
    {
        using var folder = new TempFolder();
        using var settings = Settings(folder);
        var store = new FakeStatementStore { Rows = [Movements.Stored(1, Movements.Create())] };
        using var shell = CreateShell(folder, settings, store, new FakeReportModelFactory(), withRules: false);

        await shell.InitializeAsync();

        await WaitUntilAsync(() => shell.EmptyMessage.Contains("لم يتم تحميل قواعد التصنيف", StringComparison.Ordinal));
        Assert.IsTrue(shell.IsEmpty);
        Assert.IsFalse(shell.HasContent);
        StringAssert.Contains(shell.Overview.EmptyMessage, "لم يتم تحميل قواعد التصنيف");
    }

    [TestMethod]
    public async Task AnEmptyDatabaseAsksForAnImportInsteadOfDrawingEmptyCharts()
    {
        using var folder = new TempFolder();
        using var settings = Settings(folder);
        var models = new FakeReportModelFactory();
        using var shell = CreateShell(folder, settings, new FakeStatementStore(), models);

        await shell.InitializeAsync();

        await WaitUntilAsync(() => shell.EmptyMessage.Contains("لا توجد حركات بعد", StringComparison.Ordinal));
        Assert.IsTrue(shell.IsEmpty);
        Assert.AreEqual(0, models.BuildCount);
    }

    [TestMethod]
    public async Task AFilterThatMatchesNothingSaysSoAndClearingItBringsThePagesBack()
    {
        using var folder = new TempFolder();
        using var settings = Settings(folder);
        var rows = new[] { Movements.Stored(1, Movements.Create()) };
        var store = new FakeStatementStore { Rows = rows };
        var model = new ReportModelBuilder(folder.Combine("rows.db")).Build(rows, new FakeClassifier());
        var models = new FakeReportModelFactory
        {
            Build = (filter, kept) => filter.IsActive ? ReportBuild.Empty : new ReportBuild(model, kept),
        };
        using var shell = CreateShell(folder, settings, store, models);
        await shell.InitializeAsync();
        await WaitUntilAsync(() => shell.HasContent);
        Assert.AreEqual(1, shell.Rows.RowCount);

        shell.FilterSearch = "no such merchant";

        await WaitUntilAsync(() => shell.IsEmpty);
        StringAssert.Contains(shell.EmptyMessage, "لا توجد حركات مطابقة لهذه المرشحات");
        Assert.AreEqual(0, shell.Rows.RowCount);

        shell.ClearFilterCommand.Execute(null);

        await WaitUntilAsync(() => shell.HasContent);
        Assert.AreEqual(1, shell.Rows.RowCount);
    }
}

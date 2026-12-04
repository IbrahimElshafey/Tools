using System.Diagnostics;
using System.IO;
using System.Text;
using AlRajhiParser.Core;
using AlRajhiParser.Core.Classification;
using AlRajhiParser.Core.Services;
using AlRajhiParser.Core.Storage;
using AlRajhiParser.Tests.Support;

namespace AlRajhiParser.Tests;

/// <summary>
/// The command line as a user runs it: the executable is started, its streams are read and its exit
/// code is checked. The goldens hold the console output, so a change in the queries or in the printing
/// has to be accepted in a diff. Skipped when the tool has not been built next to the tests.
/// </summary>
[TestClass]
public sealed class CliParityTests
{
    private const string TargetFramework = "net8.0-windows";

    private static string RepositoryRoot { get; } = FindRepositoryRoot();

    private static string Configuration { get; } = new DirectoryInfo(AppContext.BaseDirectory).Parent!.Name;

    private static string CliFolder { get; } = Path.Combine(RepositoryRoot, "AlRajhiParser", "bin", Configuration, TargetFramework);

    private static string CliPath { get; } = Path.Combine(CliFolder, "AlRajhiParser.exe");

    [TestMethod]
    public void ReportPrintsTheSameYearlySummaryAsBefore()
    {
        using var folder = new TempFolder();

        var run = Run(folder, "--report", "15_yearly_summary", Database(folder), TestData.SampleConfig);

        Assert.AreEqual(0, run.ExitCode, run.Error);
        GoldenFile.Verify(TestData.Golden("cli-report-15-yearly-summary.golden.txt"), run.Output);
    }

    [TestMethod]
    public void UncategorizedPrintsTheSameWorkListAsBefore()
    {
        using var folder = new TempFolder();
        var database = Database(folder);

        var run = Run(folder, "--uncategorized", database, TestData.SampleConfig);

        Assert.AreEqual(0, run.ExitCode, run.Error);

        // The database is a temporary file, so its path is the one thing in the output that cannot repeat.
        GoldenFile.Verify(TestData.Golden("cli-uncategorized.golden.txt"), run.Error.Replace(database, "<database>"));
    }

    [TestMethod]
    public void ParseFailsWhenTheStatementIsMissing()
    {
        using var folder = new TempFolder();

        var run = Run(folder, "--parse-old", folder.Combine("missing.pdf"), TestData.SampleConfig);

        Assert.AreEqual(1, run.ExitCode);
        StringAssert.Contains(run.Error, "File not found:");
    }

    [TestMethod]
    public void ParseOfAStatementWithoutMovementsExitsWithTwo()
    {
        using var folder = new TempFolder();

        var run = Run(folder, "--parse-old", TestData.EmptyPdf, TestData.SampleConfig);

        Assert.AreEqual(2, run.ExitCode, run.Error);
        StringAssert.Contains(run.Error, "No transactions found");
    }

    [TestMethod]
    public void TheTabOutputKeepsTheFourColumns()
    {
        using var folder = new TempFolder();

        var run = Run(folder, "--parse-old", TestData.SamplePdf, TestData.SampleConfig);

        Assert.AreEqual(0, run.ExitCode, run.Error);
        StringAssert.StartsWith(run.Output, "التاريخ\tالبيان\tالقيمة\tالفئة\n");
    }

    /// <summary>
    /// A database holding the sample statement, written through the same store the CLI writes with, so
    /// the query commands have rows to answer over.
    /// </summary>
    private static string Database(TempFolder folder)
    {
        var path = folder.Combine("statements.db");
        var parser = new StatementParser(new PdfStatementReader(), CategoryClassifier.Load(TestData.SampleConfig));
        var rows = parser.Parse([TestData.SamplePdf], new ParseOptions()).Transactions;

        new SqliteStatementStore().SaveAsync(path, rows, CancellationToken.None).GetAwaiter().GetResult();
        return path;
    }

    /// <summary>
    /// Starts the tool the way a user does: from a folder of its own, so the database it writes stays
    /// out of the tree, and with stdin closed so the command prompt ends instead of waiting.
    /// </summary>
    private static (int ExitCode, string Output, string Error) Run(TempFolder folder, params string[] arguments)
    {
        Assert.IsTrue(File.Exists(CliPath), $"'{CliPath}' is missing; build the solution before running this test.");

        var start = new ProcessStartInfo(CliPath)
        {
            WorkingDirectory = folder.Folder,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
        };

        foreach (var argument in arguments) start.ArgumentList.Add(argument);

        using var process = Process.Start(start) ?? throw new InvalidOperationException("The tool did not start.");
        process.StandardInput.Close();

        var output = process.StandardOutput.ReadToEnd();
        var error = process.StandardError.ReadToEnd();

        Assert.IsTrue(process.WaitForExit(120_000), "the tool did not finish within two minutes");
        return (process.ExitCode, output, error);
    }

    /// <summary>The folder holding <c>Tools.slnx</c>: the build output sits under it.</summary>
    private static string FindRepositoryRoot()
    {
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
        {
            if (File.Exists(Path.Combine(directory.FullName, "Tools.slnx"))) return directory.FullName;
        }

        throw new DirectoryNotFoundException("'Tools.slnx' was not found above the test output folder.");
    }
}

using System.IO;
using AlRajhiParser.Core;
using AlRajhiParser.Core.Classification;
using AlRajhiParser.Core.Services;
using AlRajhiParser.Tests.Support;

namespace AlRajhiParser.Tests;

/// <summary>
/// A folder of statements is expected to contain junk, so the parser reports what went wrong instead
/// of throwing: these are the messages a user sees, and the counts the exit code is built from.
/// </summary>
[TestClass]
public sealed class ParserWarningTests
{
    private static readonly CategoryClassifier Classifier = CategoryClassifier.Load(TestData.SampleConfig);

    private static StatementParser Parser(FakeStatementReader reader, params string[] folders)
        => new(reader, Classifier, folders);

    /// <summary>A statement with one debit of 100.00, an opening balance of 1,000.00 and a closing one of 900.00.</summary>
    private static string[][] Statement(string balance = "900.00", string closing = "900.00", string account = "1234567890123")
        =>
        [
            ["Account Number", account],
            ["Opening Balance", "1000.00", "SAR"],
            ["Closing Balance", closing, "SAR"],
            ["POS PURCHASE MERCHANT"],
            ["2026/01/12", balance, "SAR", "0.00", "SAR", "100.00", "SAR"],
        ];

    [TestMethod]
    public void ReportsAMissingFileAndFailsTheRun()
    {
        using var folder = new TempFolder();
        var result = Parser(new FakeStatementReader(), folder.Folder, folder.Folder).Parse(["missing.pdf"], new ParseOptions());

        Assert.AreEqual(1, result.FilesFailed);
        Assert.AreEqual($"File not found: {Path.GetFullPath("missing.pdf")}", result.Warnings[0].Message);
    }

    [TestMethod]
    public void SaysWhereABareNameWasLookedFor()
    {
        using var executable = new TempFolder();
        using var working = new TempFolder();

        var result = Parser(new FakeStatementReader(), executable.Folder, working.Folder)
            .Parse(["missing.pdf"], new ParseOptions());

        Assert.AreEqual(
            $"Looked next to the executable ('{executable.Folder}') and in the current directory ('{working.Folder}').",
            result.Warnings[1].Message);
    }

    [TestMethod]
    public void ReportsAFileItCouldNotRead()
    {
        using var folder = new TempFolder();
        var path = folder.Touch("broken.pdf");

        var reader = new FakeStatementReader();
        reader.Failures[path] = "not a PDF";

        var result = Parser(reader, folder.Folder).Parse([path], new ParseOptions());

        Assert.AreEqual(1, result.FilesFailed);
        Assert.AreEqual($"Could not read '{path}': not a PDF", result.Warnings.Single().Message);
    }

    [TestMethod]
    public void ReportsAFileWithoutTransactionsWithoutFailing()
    {
        using var folder = new TempFolder();
        var path = folder.Touch("empty.pdf");

        var result = Parser(new FakeStatementReader().Add(path, ["Ref. 1", "nothing here"]), folder.Folder)
            .Parse([path], new ParseOptions());

        Assert.AreEqual(0, result.FilesFailed);
        Assert.AreEqual(
            "No transactions found - is this an Al Rajhi account statement PDF?",
            result.Warnings.Single().Message);
    }

    [TestMethod]
    public void ReportsABalanceThatDoesNotFollowFromTheMovements()
    {
        using var folder = new TempFolder();
        var path = folder.Touch("statement.pdf");

        var result = Parser(new FakeStatementReader().Add(path, Statement(balance: "950.00", closing: "950.00")), folder.Folder)
            .Parse([path], new ParseOptions());

        Assert.AreEqual(
            "Balance mismatch at 2026/01/12: expected 900.00, statement shows 950.00.",
            result.Warnings.Single(warning => warning.Message.StartsWith("Balance mismatch", StringComparison.Ordinal)).Message);
    }

    [TestMethod]
    public void ReportsAClosingBalanceThatDoesNotMatchTheLastMovement()
    {
        using var folder = new TempFolder();
        var path = folder.Touch("statement.pdf");

        var result = Parser(new FakeStatementReader().Add(path, Statement(closing: "1000.00")), folder.Folder)
            .Parse([path], new ParseOptions());

        Assert.AreEqual(
            "Closing balance mismatch: statement says 1000.00, parsed 900.00.",
            result.Warnings.Single(warning => warning.Message.StartsWith("Closing balance", StringComparison.Ordinal)).Message);
    }

    [TestMethod]
    public void SkipsTheMovementTwoStatementsShare()
    {
        using var folder = new TempFolder();
        var first = folder.Touch("first.pdf");
        var second = folder.Touch("second.pdf");

        var result = Parser(new FakeStatementReader().Add(first, Statement()).Add(second, Statement()), folder.Folder)
            .Parse([first, second], new ParseOptions());

        Assert.AreEqual(1, result.DuplicatesSkipped);
        Assert.AreEqual(1, result.Transactions.Count);
    }

    [TestMethod]
    public void StopsWhenTheCallerCancels()
    {
        using var folder = new TempFolder();
        var path = folder.Touch("statement.pdf");
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();

        var parser = Parser(new FakeStatementReader().Add(path, Statement()), folder.Folder);

        Assert.ThrowsExactly<OperationCanceledException>(
            () => parser.Parse([path], new ParseOptions(), null, cancellation.Token));
    }
}

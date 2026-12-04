using System.Globalization;
using System.IO;
using AlRajhiParser.Core;
using AlRajhiParser.Core.Reports;
using AlRajhiParser.Tests.Support;
using Microsoft.Data.Sqlite;

namespace AlRajhiParser.Tests;

/// <summary>
/// The *.sql answers. The runner is thin, so what matters is which files it picks, how it names a
/// result and how it writes the cells.
/// </summary>
[TestClass]
public sealed class QueryRunnerTests
{
    private static readonly string[] Queries = ["01_views.sql", "02_uncategorized.sql", "16_top_merchants.sql"];

    private static readonly string[] Everything = ["all"];

    private static readonly string[] SetupAndUncategorized = ["01_views.sql", "02_uncategorized.sql"];

    private static readonly string[] SetupAndMerchants = ["01_views.sql", "16_top_merchants.sql"];

    private static readonly string[] Uncategorized = ["02_uncategorized"];

    private static readonly string[] Merchants = ["merchants"];

    private static readonly string[] Top = ["TOP"];

    private static readonly string[] Nothing = ["nothing"];

    private static readonly string[] SetupOnly = ["01_views.sql"];

    private static readonly string[] FirstAndSecond = ["First", "Second"];

    private static readonly string[] Money = ["1234.50", "0.00"];

    private static readonly string[] EmptyCell = [""];

    private static readonly string[] IsoDate = ["2026-01-12"];

    /// <summary>
    /// The runner opens the database read-write, so the file has to exist: creating it here is the
    /// cheapest stand-in for the tool's own save.
    /// </summary>
    private static QueryResult Run(TempFolder folder, string sql)
    {
        var database = folder.Combine("queries.db");
        using (var connection = new SqliteConnection(new SqliteConnectionStringBuilder
               {
                   DataSource = database,
                   Mode = SqliteOpenMode.ReadWriteCreate,
               }.ToString()))
        {
            connection.Open();
        }

        return QueryRunner.Run(database, folder.Write("query.sql", sql));
    }

    [TestMethod]
    public void SelectKeepsEverythingWhenNothingWasAskedFor()
        => CollectionAssert.AreEqual(Queries, QueryRunner.Select(Queries, []).ToArray());

    [TestMethod]
    public void SelectKeepsEverythingForAll()
        => CollectionAssert.AreEqual(Queries, QueryRunner.Select(Queries, Everything).ToArray());

    [TestMethod]
    public void SelectAlwaysRunsTheSetupScripts()
        => CollectionAssert.AreEqual(
            SetupAndUncategorized,
            QueryRunner.Select(Queries, Uncategorized).ToArray());

    [TestMethod]
    public void SelectMatchesPartOfTheName()
        => CollectionAssert.AreEqual(
            SetupAndMerchants,
            QueryRunner.Select(Queries, Merchants).ToArray());

    [TestMethod]
    public void SelectMatchesIgnoringCase()
        => CollectionAssert.Contains(QueryRunner.Select(Queries, Top).ToArray(), "16_top_merchants.sql");

    [TestMethod]
    public void SelectKeepsTheSetupScriptEvenWhenNothingMatches()
        => CollectionAssert.AreEqual(SetupOnly, QueryRunner.Select(Queries, Nothing).ToArray());

    [TestMethod]
    public void TheTitleIsTheFirstCommentLine()
        => Assert.AreEqual("What is still open", Run(new TempFolder(), "-- What is still open\nSELECT 1 AS One;").Title);

    [TestMethod]
    public void TheNameIsTheFileName()
    {
        using var folder = new TempFolder();

        Assert.AreEqual("query", Run(folder, "SELECT 1 AS One;").Name);
    }

    [TestMethod]
    public void TheColumnsComeBackInOrder()
    {
        using var folder = new TempFolder();

        CollectionAssert.AreEqual(FirstAndSecond, Run(folder, "SELECT 1 AS First, 2 AS Second;").Columns.ToArray());
    }

    [TestMethod]
    public void MoneyKeepsTwoPlacesAndCountsStayWhole()
    {
        using var folder = new TempFolder();

        Assert.AreEqual("1234.50|0", string.Join('|', Run(folder, "SELECT 1234.5 AS Amount, 0 AS Zero;").Rows.Single()));
    }

    [TestMethod]
    public void MissingValuesAreWrittenAsEmptyCells()
    {
        using var folder = new TempFolder();

        Assert.AreEqual(string.Empty, string.Join('|', Run(folder, "SELECT NULL AS Empty;").Rows.Single()));
    }

    [TestMethod]
    public void DatesAreWrittenAsIsoText()
    {
        using var folder = new TempFolder();

        CollectionAssert.AreEqual(IsoDate, Run(folder, "SELECT '2026-01-12' AS Date;").Rows.Single());
    }

    [TestMethod]
    public void WritePrintsTheRowsAsTabs()
    {
        using var writer = new StringWriter(CultureInfo.InvariantCulture);
        var result = new QueryResult("query", "Totals", ["Month", "Total"], [["2026-01", "100.00"]]);

        QueryRunner.Write(result, writer);

        Assert.AreEqual(
            "== Totals ==\nMonth\tTotal\n2026-01\t100.00\n",
            writer.ToString().ReplaceLineEndings("\n"));
    }

    [TestMethod]
    public void WriteSaysWhenThereAreNoRows()
    {
        using var writer = new StringWriter(CultureInfo.InvariantCulture);
        var result = new QueryResult("query", "Totals", ["Month"], []);

        QueryRunner.Write(result, writer);

        Assert.AreEqual("== Totals ==\n(no rows)\n", writer.ToString().ReplaceLineEndings("\n"));
    }
}

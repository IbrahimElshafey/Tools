using AlRajhiParser.Core;
using AlRajhiParser.Core.Classification;
using AlRajhiParser.Core.Services;
using AlRajhiParser.Tests.Support;

namespace AlRajhiParser.Tests;

/// <summary>
/// The parser against a real statement. The golden is the whole parsed output, so a change in the
/// block assembly, the classification or the de-duplication has to show up in the diff.
/// </summary>
[TestClass]
public sealed class ParserGoldenTests
{
    private static readonly CategoryClassifier Classifier = CategoryClassifier.Load(TestData.SampleConfig);

    private static ParseResult Parse(ParseOptions? options = null)
        => new StatementParser(new PdfStatementReader(), Classifier).Parse([TestData.SamplePdf], options ?? new ParseOptions());

    [TestMethod]
    public void ParseSampleStatementMatchesGolden()
        => GoldenFile.Verify(TestData.Golden("smaple.golden.tsv"), TestData.Serialize(Parse().Transactions));

    [TestMethod]
    public void ParseSampleStatementFindsEveryMovement()
        => Assert.AreEqual(8, Parse().Transactions.Count, "the sample statement holds eight movements");

    [TestMethod]
    public void ParseSampleStatementReconcilesBothBalances()
    {
        var problems = Parse().Warnings
            .Where(warning => warning.Severity != WarningSeverity.Info)
            .Select(warning => warning.Message)
            .ToList();

        Assert.AreEqual(0, problems.Count, string.Join(" | ", problems));
    }

    [TestMethod]
    public void ParseSampleStatementHidesExcludedRowsWhenAsked()
        => Assert.AreEqual(7, Parse(new ParseOptions(ApplyExclusions: true)).Transactions.Count);

    [TestMethod]
    public void ParseSampleStatementSaysWhatTheFiltersHid()
    {
        var hidden = Parse(new ParseOptions(ApplyExclusions: true)).Warnings
            .Single(warning => warning.Message.Contains("hidden by the exclusion filters", StringComparison.Ordinal));

        Assert.AreEqual(
            "1 transaction hidden by the exclusion filters (categories: تحويلات داخلية, ادخار تلقائي, استرداد, راتب; "
            + "descriptions: عملية تحويل بين حسابات العميل, التحويل التلقائي, عملية تحويل داخلية).",
            hidden.Message);
    }

    [TestMethod]
    public void ParseSampleStatementNamesEveryMerchant()
    {
        var unnamed = Parse().Transactions.Where(row => row.Merchant.Length == 0).Select(row => row.Description).ToList();

        Assert.AreEqual(0, unnamed.Count, string.Join(" | ", unnamed));
    }
}

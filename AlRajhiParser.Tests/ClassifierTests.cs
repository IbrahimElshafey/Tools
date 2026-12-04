using System.IO;
using AlRajhiParser.Core.Classification;
using AlRajhiParser.Tests.Support;

namespace AlRajhiParser.Tests;

/// <summary>The rules in the shipped category file, and the errors a broken one has to raise.</summary>
[TestClass]
public sealed class ClassifierTests
{
    private static readonly CategoryClassifier Classifier = CategoryClassifier.Load(TestData.SampleConfig);

    private static CategoryClassifier Load(TempFolder folder, string json)
        => CategoryClassifier.Load(folder.Write("appsettings.json", json));

    private const string OneRule = """
        {
          "Categories": {
            "Fallback": { "Credit": "in", "Debit": "out" },
            "Rules": [
              { "Name": "coffee", "Side": "Debit", "Pattern": [ "starbucks" ] }
            ]
          }
        }
        """;

    [TestMethod]
    public void LoadsEveryRuleInTheShippedFile()
        => Assert.AreEqual(44, Classifier.RuleCount);

    [TestMethod]
    public void NamesADebitByTheFirstMatchingRule()
    {
        var match = Classifier.Classify("شراء عبر نقاط البيع أثير (محلي) | AL-OTHAIM MARKETS COMP, RIYADH, SA", -44.68m);

        Assert.AreEqual("بقالة|بقالة|Expense", $"{match.Category}|{match.Group}|{match.Flow}");
    }

    [TestMethod]
    public void NamesACreditByItsOwnRule()
    {
        var match = Classifier.Classify("إضافة راتب", 15_000m);

        Assert.AreEqual("راتب|دخل|Income", $"{match.Category}|{match.Group}|{match.Flow}");
    }

    [TestMethod]
    public void ACreditRuleNeverNamesADebit()
    {
        var match = Classifier.Classify("إضافة راتب", -15_000m);

        Assert.AreEqual("مصروفات آخرى|أخرى|Uncategorized", $"{match.Category}|{match.Group}|{match.Flow}");
    }

    [TestMethod]
    public void ABothRuleNamesEitherSide()
    {
        var paid = Classifier.Classify("مدفوعات فيزا", -1_000m);
        var refunded = Classifier.Classify("مدفوعات فيزا", 1_000m);

        Assert.AreEqual(paid, refunded);
    }

    [TestMethod]
    public void AnUnmatchedDebitGetsTheDebitFallback()
        => Assert.AreEqual("مصروفات آخرى", Classifier.Classify("nothing matches this", -1m).Category);

    [TestMethod]
    public void AnUnmatchedCreditGetsTheCreditFallback()
        => Assert.AreEqual("دخول آخرى", Classifier.Classify("nothing matches this", 1m).Category);

    [TestMethod]
    public void AMovementBetweenTheHoldersOwnAccountsIsAnInternalTransfer()
        => Assert.AreEqual(
            CategoryClassifier.InternalTransferCategory,
            Classifier.Classify("transfer to 251608016126217", -1_000m).Category);

    [TestMethod]
    public void AChannelRuleIsReportedAsUncategorized()
    {
        using var folder = new TempFolder();
        var classifier = Load(folder, """
            {
              "Categories": {
                "PlaceholderCategories": [ "pos purchase" ],
                "Rules": [ { "Name": "pos purchase", "Side": "Debit", "Pattern": [ "pos" ] } ]
              }
            }
            """);

        var match = classifier.Classify("pos purchase", -10m);

        Assert.AreEqual($"{CategoryClassifier.OtherGroup}|{Flows.Uncategorized}", $"{match.Group}|{match.Flow}");
    }

    [TestMethod]
    public void TheFallbackLabelNamesBothSides()
        => Assert.AreEqual("دخول آخرى / مصروفات آخرى", Classifier.FallbackLabel);

    [TestMethod]
    public void TheFallbacksCountAsUnnamed()
        => Assert.IsTrue(Classifier.IsFallback("مصروفات آخرى") && Classifier.IsFallback("دخول آخرى"));

    [TestMethod]
    public void ANamedCategoryIsNotUnnamed()
        => Assert.IsFalse(Classifier.IsFallback("بقالة"));

    [TestMethod]
    public void TheReviewCategoriesAreTheChannelsWithoutAMerchant()
        => Assert.IsTrue(Classifier.IsReview("مشتريات نقاط البيع") && Classifier.IsReview("مشتريات إنترنت"));

    [TestMethod]
    public void ARealCategoryIsNotUnderReview()
        => Assert.IsFalse(Classifier.IsReview("بقالة"));

    [TestMethod]
    public void TheExcludedCategoriesAreHiddenFromTheTabOutput()
        => Assert.IsTrue(Classifier.IsCategoryExcluded("راتب"));

    [TestMethod]
    public void AnOrdinaryCategoryIsNotHidden()
        => Assert.IsFalse(Classifier.IsCategoryExcluded("بقالة"));

    [TestMethod]
    public void AnExcludedDescriptionIsHiddenFromTheTabOutput()
        => Assert.IsTrue(Classifier.IsDescriptionExcluded("عملية تحويل بين حسابات العميل | ..."));

    [TestMethod]
    public void TheMatchTextJoinsTheThreeColumns()
        => Assert.AreEqual("type | note | description", CategoryMatch.Text("type", "note", "description"));

    [TestMethod]
    public void TheMatchTextSkipsTheEmptyColumns()
        => Assert.AreEqual("description", CategoryMatch.Text("", " ", "description"));

    [TestMethod]
    public void AConfigWithoutRulesIsRejected()
    {
        using var folder = new TempFolder();

        Assert.ThrowsExactly<InvalidDataException>(() => Load(folder, """{ "Categories": { } }"""));
    }

    [TestMethod]
    public void ARuleWithoutAPatternIsRejected()
    {
        using var folder = new TempFolder();

        Assert.ThrowsExactly<InvalidDataException>(
            () => Load(folder, """{ "Categories": { "Rules": [ { "Name": "coffee" } ] } }"""));
    }

    [TestMethod]
    public void AnUnknownSideIsRejected()
    {
        using var folder = new TempFolder();

        Assert.ThrowsExactly<InvalidDataException>(
            () => Load(folder, """{ "Categories": { "Rules": [ { "Name": "coffee", "Side": "sideways", "Pattern": [ "x" ] } ] } }"""));
    }

    [TestMethod]
    public void AnUnknownFlowIsRejected()
    {
        using var folder = new TempFolder();

        Assert.ThrowsExactly<InvalidDataException>(
            () => Load(folder, """{ "Categories": { "Rules": [ { "Name": "coffee", "Flow": "Bogus", "Pattern": [ "x" ] } ] } }"""));
    }

    [TestMethod]
    public void ARuleWithoutASideIsTreatedAsADebit()
    {
        using var folder = new TempFolder();
        var warnings = new List<string>();
        var classifier = CategoryClassifier.Load(
            folder.Write("appsettings.json", """
                {
                  "Categories": {
                    "Rules": [ { "Name": "coffee", "Pattern": [ "starbucks" ] } ]
                  }
                }
                """),
            warnings.Add);

        Assert.AreEqual("coffee", classifier.Classify("starbucks", -10m).Category);
        StringAssert.StartsWith(warnings.Single(), "Rules without 'Side' in");
    }

    [TestMethod]
    public void AnExclusionThatNamesNothingIsReported()
    {
        using var folder = new TempFolder();
        var warnings = new List<string>();
        _ = CategoryClassifier.Load(
            folder.Write("appsettings.json", """
                {
                  "Categories": {
                    "ExcludeCategories": [ "typo" ],
                    "Rules": [ { "Name": "coffee", "Pattern": [ "starbucks" ] } ]
                  }
                }
                """),
            warnings.Add);

        StringAssert.Contains(warnings.Single(warning => warning.Contains("'typo'", StringComparison.Ordinal)), "'typo'");
    }

    [TestMethod]
    public void LoadedRulesStillWorkAfterAWarning()
    {
        using var folder = new TempFolder();
        var classifier = Load(folder, OneRule);

        Assert.AreEqual("coffee", classifier.Classify("starbucks", -10m).Category);
    }
}

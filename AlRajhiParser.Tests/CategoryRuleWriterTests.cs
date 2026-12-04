using System.IO;
using AlRajhiParser.Core;
using AlRajhiParser.Core.Classification;
using AlRajhiParser.Tests.Support;

namespace AlRajhiParser.Tests;

/// <summary>
/// Naming a merchant writes one rule into the category file. The file is hand-written and full of
/// comments, so the writer inserts text instead of re-serialising it, and refuses to save anything the
/// classifier could not read back.
/// </summary>
[TestClass]
public sealed class CategoryRuleWriterTests
{
    private const string Commented = """
        {
          // A note a user put here on purpose.
          "Categories": {
            "Rules": [
              {
                "Name": "بقالة",
                "Group": "بقالة",
                "Flow": "Expense",
                "Side": "Debit",
                "Pattern": [ "othaim" ]
              }
            ]
          }
        }
        """;

    [TestMethod]
    public void AddsTheRuleFirstSoItWinsOverTheBroadRules()
    {
        using var folder = new TempFolder();
        var path = folder.Write("appsettings.json", Commented);

        CategoryRuleWriter.AddRule(path, "مطاعم", "NEW MERCHANT", "مطاعم", Flows.Expense);

        var classifier = CategoryClassifier.Load(path);
        var match = classifier.Classify("NEW MERCHANT BRANCH 12", -95m);

        Assert.AreEqual(
            "مطاعم|مطاعم|Expense|2",
            $"{match.Category}|{match.Group}|{match.Flow}|{classifier.RuleCount}");
    }

    [TestMethod]
    public void LeavesTheRulesThatWereAlreadyThereAlone()
    {
        using var folder = new TempFolder();
        var path = folder.Write("appsettings.json", Commented);

        CategoryRuleWriter.AddRule(path, "مطاعم", "NEW MERCHANT", "مطاعم", Flows.Expense);

        var classifier = CategoryClassifier.Load(path);

        Assert.AreEqual("بقالة", classifier.Classify("othaim market", -40m).Category);
    }

    [TestMethod]
    public void KeepsTheCommentsTheFileAlreadyHad()
    {
        using var folder = new TempFolder();
        var path = folder.Write("appsettings.json", Commented);

        CategoryRuleWriter.AddRule(path, "مطاعم", "NEW MERCHANT", "مطاعم", Flows.Expense);

        StringAssert.Contains(File.ReadAllText(path), "// A note a user put here on purpose.");
    }

    [TestMethod]
    public void FindsTheRulesEvenWhenArabicTextComesFirst()
    {
        const string ArabicFirst = """
            {
              "Categories": {
                "PlaceholderCategories": [ "شراء عبر نقاط البيع", "مصروفات آخرى" ],
                // Filed by hand, not by a channel.
                "Rules": [
                  { "Name": "بقالة", "Group": "بقالة", "Flow": "Expense", "Side": "Debit", "Pattern": [ "othaim" ] }
                ]
              }
            }
            """;

        using var folder = new TempFolder();
        var path = folder.Write("appsettings.json", ArabicFirst);

        CategoryRuleWriter.AddRule(path, "مطاعم", "NEW MERCHANT", "مطاعم", Flows.Expense);

        var classifier = CategoryClassifier.Load(path);
        Assert.AreEqual("مطاعم|2", $"{classifier.Classify("NEW MERCHANT", -95m).Category}|{classifier.RuleCount}");
        Assert.AreEqual("بقالة", classifier.Classify("othaim market", -40m).Category);
    }

    [TestMethod]
    public void WritesTheNameTheWayTheFileAlreadyWritesIt()
    {
        using var folder = new TempFolder();
        var path = folder.Write("appsettings.json", Commented);

        CategoryRuleWriter.AddRule(path, "مطاعم ومقاهي", "NEW MERCHANT", "مطاعم ومقاهي", Flows.Expense);

        var text = File.ReadAllText(path);
        StringAssert.Contains(text, "\"مطاعم ومقاهي\"");
        StringAssert.Contains(text, "\"NEW MERCHANT\"");
    }

    [TestMethod]
    public void NamesTheCategoryEvenWhenNoGroupIsGiven()
    {
        using var folder = new TempFolder();
        var path = folder.Write("appsettings.json", Commented);

        CategoryRuleWriter.AddRule(path, "مطاعم", "NEW MERCHANT");

        var match = CategoryClassifier.Load(path).Classify("new merchant", -95m);

        Assert.AreEqual("مطاعم", match.Category);
        Assert.AreEqual(Flows.Expense, match.Flow);
    }

    [TestMethod]
    public void RefusesAFileWithNoRulesInsteadOfWritingGarbage()
    {
        using var folder = new TempFolder();
        var path = folder.Write("appsettings.json", """{ "Categories": { } }""");

        Assert.ThrowsExactly<InvalidDataException>(
            () => CategoryRuleWriter.AddRule(path, "مطاعم", "NEW MERCHANT"));
    }

    [TestMethod]
    public void RefusesAnEmptyPattern()
    {
        using var folder = new TempFolder();
        var path = folder.Write("appsettings.json", Commented);

        Assert.ThrowsExactly<ArgumentException>(() => CategoryRuleWriter.AddRule(path, "مطاعم", "   "));
    }

    [TestMethod]
    public void OffersTheRuleCategoriesWithoutTheChannelPlaceholders()
    {
        const string WithPlaceholder = """
            {
              "Categories": {
                "PlaceholderCategories": [ "شراء عبر نقاط البيع" ],
                "Rules": [
                  { "Name": "شراء عبر نقاط البيع", "Pattern": [ "pos" ] },
                  { "Name": "بقالة", "Group": "بقالة", "Flow": "Expense", "Side": "Debit", "Pattern": [ "othaim" ] },
                  { "Name": "بقالة", "Group": "بقالة", "Flow": "Expense", "Side": "Debit", "Pattern": [ "panda" ] }
                ]
              }
            }
            """;

        using var folder = new TempFolder();
        var categories = CategoryClassifier.Load(folder.Write("appsettings.json", WithPlaceholder)).Categories;

        Assert.AreEqual(1, categories.Count);
        Assert.AreEqual("بقالة", categories[0].Name);
        Assert.AreEqual("بقالة", categories[0].Group);
        Assert.AreEqual("Expense", categories[0].Flow);
    }
}

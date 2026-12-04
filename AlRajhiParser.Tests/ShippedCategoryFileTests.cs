using System.IO;
using System.Text.RegularExpressions;

using AlRajhiParser.Core;
using AlRajhiParser.Core.Classification;
using AlRajhiParser.Tests.Support;

namespace AlRajhiParser.Tests;

/// <summary>
/// The category file that ships with the app is hand-written, commented and mostly Arabic, and it is
/// the file a user actually edits when they name a merchant from the work list. The writer finds the
/// rules array by byte offset but edits text, so this test runs it against the real file.
/// </summary>
[TestClass]
public sealed class ShippedCategoryFileTests
{
    [TestMethod]
    public void NamingAMerchantInTheShippedFileKeepsEveryCommentAndRule()
    {
        var source = Path.GetFullPath(Path.Combine(
            AppContext.BaseDirectory, "..", "..", "..", "..", "AlRajhiParser", "appsettings.json"));
        Assert.IsTrue(File.Exists(source), source);

        var original = File.ReadAllText(source);
        using var folder = new TempFolder();
        var path = folder.Write("appsettings.json", original);

        CategoryRuleWriter.AddRule(path, "مطاعم ومقاهي", "PROBE MERCHANT", "مطاعم ومقاهي", Flows.Expense);

        var updated = File.ReadAllText(path);
        var after = CategoryClassifier.Load(path);

        Assert.AreEqual(CommentCount(original), CommentCount(updated));
        Assert.AreEqual(CategoryClassifier.Load(source).RuleCount + 1, after.RuleCount);
        Assert.AreEqual("مطاعم ومقاهي", after.Classify("PROBE MERCHANT 1", -10m).Category);
        Assert.AreEqual("مطاعم ومقاهي", after.Classify("PROBE MERCHANT 1", -10m).Group);
    }

    private static int CommentCount(string text) => Regex.Count(text, "//");
}

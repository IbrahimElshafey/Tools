using System.IO;
using AlRajhiParser.Core.Services;
using AlRajhiParser.Tests.Support;

namespace AlRajhiParser.Tests;

/// <summary>Which files a run picks up, and in which order.</summary>
[TestClass]
public sealed class ParserFolderTests
{
    /// <summary>Write times are set explicitly: the order of the rows is the order of the statements.</summary>
    private static string Add(TempFolder folder, string name, int day)
    {
        var path = folder.Write(name, name);
        File.SetLastWriteTimeUtc(path, new DateTime(2026, 1, day, 0, 0, 0, DateTimeKind.Utc));
        return path;
    }

    [TestMethod]
    public void ScanReturnsEveryPdfOldestFirst()
    {
        using var folder = new TempFolder();
        var newest = Add(folder, "newest.pdf", 3);
        var oldest = Add(folder, "oldest.pdf", 1);
        var middle = Add(folder, "middle.pdf", 2);
        Add(folder, "notes.txt", 4);

        CollectionAssert.AreEqual(
            new[] { oldest, middle, newest },
            StatementFiles.Scan([folder.Folder]).ToArray());
    }

    [TestMethod]
    public void ScanKeepsOnlyTheNewestStatements()
    {
        using var folder = new TempFolder();
        Add(folder, "one.pdf", 1);
        var middle = Add(folder, "two.pdf", 2);
        var newest = Add(folder, "three.pdf", 3);

        CollectionAssert.AreEqual(
            new[] { middle, newest },
            StatementFiles.Scan([folder.Folder], newest: 2).ToArray());
    }

    [TestMethod]
    public void ScanIgnoresTheFoldersBelowUnlessAsked()
    {
        using var folder = new TempFolder();
        var top = Add(folder, "top.pdf", 1);
        Add(folder, Path.Combine("archive", "deep.pdf"), 2);

        CollectionAssert.AreEqual(new[] { top }, StatementFiles.Scan([folder.Folder]).ToArray());
    }

    [TestMethod]
    public void ScanLooksBelowWhenAsked()
    {
        using var folder = new TempFolder();
        var top = Add(folder, "top.pdf", 1);
        var deep = Add(folder, Path.Combine("archive", "deep.pdf"), 2);

        CollectionAssert.AreEqual(
            new[] { top, deep },
            StatementFiles.Scan([folder.Folder], recursive: true).ToArray());
    }

    [TestMethod]
    public void ScanAcceptsTheSameFolderTwice()
    {
        using var folder = new TempFolder();
        var only = Add(folder, "only.pdf", 1);

        CollectionAssert.AreEqual(
            new[] { only },
            StatementFiles.Scan([folder.Folder, folder.Folder]).ToArray());
    }

    [TestMethod]
    public void ScanSkipsFoldersThatDoNotExist()
    {
        using var folder = new TempFolder();

        Assert.AreEqual(0, StatementFiles.Scan([folder.Combine("nowhere")]).Count);
    }

    [TestMethod]
    public void ABareNameIsNotAPath()
    {
        Assert.IsTrue(StatementFiles.IsBareName("statement.pdf"));
        Assert.IsFalse(StatementFiles.IsBareName(@"C:\statements\statement.pdf"));
        Assert.IsFalse(StatementFiles.IsBareName(@"statements\statement.pdf"));
    }

    [TestMethod]
    public void ABareNameIsResolvedInTheGivenFolders()
    {
        using var folder = new TempFolder();
        var path = folder.Write("statement.pdf", "x");

        Assert.AreEqual(Path.GetFullPath(path), StatementFiles.Resolve("statement.pdf", [folder.Folder]));
    }

    [TestMethod]
    public void APathIsKeptAsGiven()
    {
        using var folder = new TempFolder();
        var path = Path.Combine(folder.Folder, "statement.pdf");

        Assert.AreEqual(Path.GetFullPath(path), StatementFiles.Resolve(path, [folder.Combine("elsewhere")]));
    }

    [TestMethod]
    public void DescribeJoinsTheFoldersAsAPhrase()
        => Assert.AreEqual("'a' and 'b'", StatementFiles.Describe(["a", "b"]));
}

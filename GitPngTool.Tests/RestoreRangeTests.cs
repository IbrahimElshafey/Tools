using GitPngTool.Models;
using GitPngTool.Services;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System.IO;

namespace GitPngTool.Tests;

[TestClass]
public sealed class RestoreRangeTests
{
    [TestMethod]
    public void ResolveCommitRange_DefaultsToWholeArchive()
    {
        (int from, int to) = RestoreService.ResolveCommitRange(fromIndex: 0, toIndex: null, commitCount: 10);

        Assert.AreEqual(0, from);
        Assert.AreEqual(9, to);
    }

    [TestMethod]
    public void ResolveCommitRange_ReturnsRequestedSubRange()
    {
        (int from, int to) = RestoreService.ResolveCommitRange(fromIndex: 3, toIndex: 6, commitCount: 10);

        Assert.AreEqual(3, from);
        Assert.AreEqual(6, to);
    }

    [TestMethod]
    public void ResolveCommitRange_ClampsEndIndexPastLastCommit()
    {
        (int from, int to) = RestoreService.ResolveCommitRange(fromIndex: 2, toIndex: 999, commitCount: 10);

        Assert.AreEqual(2, from);
        Assert.AreEqual(9, to);
    }

    [TestMethod]
    public void ResolveCommitRange_RejectsFromIndexOutsideArchive()
    {
        var ex = Assert.ThrowsExactly<ArgumentException>(
            () => RestoreService.ResolveCommitRange(fromIndex: 500, toIndex: null, commitCount: 10));

        StringAssert.Contains(ex.Message, "500");
        StringAssert.Contains(ex.Message, "10 commit(s)");
        StringAssert.Contains(ex.Message, "0..9");
    }

    [TestMethod]
    public void ResolveCommitRange_RejectsFromGreaterThanTo()
    {
        var ex = Assert.ThrowsExactly<ArgumentException>(
            () => RestoreService.ResolveCommitRange(fromIndex: 6, toIndex: 3, commitCount: 10));

        StringAssert.Contains(ex.Message, "must not be greater than");
        StringAssert.Contains(ex.Message, "0..9");
    }

    [TestMethod]
    public void ResolveCommitRange_RejectsNegativeToIndex()
    {
        var ex = Assert.ThrowsExactly<ArgumentException>(
            () => RestoreService.ResolveCommitRange(fromIndex: 0, toIndex: -1, commitCount: 10));

        StringAssert.Contains(ex.Message, "cannot be negative");
    }

    [TestMethod]
    public void ResolveCommitRange_RejectsEmptyArchive()
    {
        Assert.ThrowsExactly<ArgumentException>(
            () => RestoreService.ResolveCommitRange(fromIndex: 0, toIndex: null, commitCount: 0));
    }

    [TestMethod]
    public void Restore_OutOfRangeFromIndex_FailsBeforeWritingAnything()
    {
        string stagingDirectory = TestPipeline.CreateTempDirectory();
        string targetDirectory = Path.Combine(TestPipeline.CreateTempDirectory(), "target");

        try
        {
            var manifest = new GitPngManifest();
            manifest.Commits.Add(new ManifestCommit { Index = 0, CommitHash = "a", CommitMessage = "one" });
            manifest.Commits.Add(new ManifestCommit { Index = 1, CommitHash = "b", CommitMessage = "two" });
            ManifestService.WriteManifest(stagingDirectory, manifest);

            var ex = Assert.ThrowsExactly<ArgumentException>(() => RestoreService.Restore(stagingDirectory, new RestoreOptions
            {
                TargetDirectory = targetDirectory,
                Mode = RestoreMode.WorkingTree,
                VerifyHashes = false,
                FromIndex = 5
            }));

            StringAssert.Contains(ex.Message, "2 commit(s)");
            Assert.IsFalse(Directory.Exists(targetDirectory), "Nothing should be written when the range is invalid.");
        }
        finally
        {
            TestPipeline.TryDeleteDirectory(stagingDirectory);
            TestPipeline.TryDeleteDirectory(Path.GetDirectoryName(targetDirectory)!);
        }
    }
}

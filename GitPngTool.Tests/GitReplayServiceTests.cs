using GitPngTool.Services;
using GitPngTool.Tests.Support;
using System.IO;

namespace GitPngTool.Tests;

/// <summary>
/// Tests for <see cref="GitReplayService"/>: replaying a patch series into a separate repository.
/// </summary>
[TestClass]
public sealed class GitReplayServiceTests
{
    [TestMethod]
    public async Task ApplySeries_PreservesAuthorIdentityAndAuthorDate()
    {
        using var source = new TempGitRepository();
        using var target = new TempGitRepository();

        source.WriteText("base.txt", "base\n");
        source.Commit("base commit");

        source.WriteText("dated.txt", "dated\n");
        source.RunGit("add", "-A");
        source.RunGit(
            "-c", "user.name=Original Author",
            "-c", "user.email=original@example.com",
            "commit", "-m", "feat: dated commit", "--date", "2020-01-02T03:04:05+02:00");
        string firstSeriesCommit = source.HeadCommit;

        target.WriteText("base.txt", "base\n");
        target.Commit("base commit");

        string destination = CreateTempDirectory();
        string mboxPath = Path.Combine(destination, GitService.PatchFileName);
        try
        {
            await GitService.ExportCommitSeriesAsync(source.Path, firstSeriesCommit, destination);

            ReplayResult result = await GitReplayService.ApplySeriesAsync(target.Path, mboxPath);

            Assert.IsTrue(result.Success, result.ErrorMessage);
            Assert.AreEqual(1, result.AppliedCommitCount);
            CollectionAssert.AreEqual(new[] { "feat: dated commit" }, result.AppliedSubjects.ToArray());

            Assert.AreEqual(
                "Original Author|original@example.com|2020-01-02T03:04:05+02:00",
                target.RunGit("log", "-n", "1", "--format=%an|%ae|%aI").Trim());

            Assert.AreEqual(
                target.RunGit("log", "-n", "1", "--format=%aI").Trim(),
                target.RunGit("log", "-n", "1", "--format=%cI").Trim(),
                "The committer date must match the author date when PreserveAuthorDateAsCommitDate is on.");
        }
        finally
        {
            DeleteDirectory(destination);
        }
    }

    [TestMethod]
    public async Task ApplySeries_Conflict_ReturnsFailureWithoutThrowing()
    {
        using var source = new TempGitRepository();
        using var target = new TempGitRepository();

        source.WriteText("conflict.txt", "base\n");
        source.Commit("base commit");
        source.WriteText("conflict.txt", "source version\n");
        string firstSeriesCommit = source.Commit("feat: change conflict file");

        target.WriteText("conflict.txt", "base\n");
        target.Commit("base commit");
        target.WriteText("conflict.txt", "target version\n");
        target.Commit("chore: local change");
        string targetHeadBefore = target.HeadCommit;

        string destination = CreateTempDirectory();
        string mboxPath = Path.Combine(destination, GitService.PatchFileName);
        try
        {
            await GitService.ExportCommitSeriesAsync(source.Path, firstSeriesCommit, destination);

            ReplayResult result = await GitReplayService.ApplySeriesAsync(target.Path, mboxPath);

            Assert.IsFalse(result.Success, "A conflicting patch must not report success.");
            Assert.IsFalse(string.IsNullOrWhiteSpace(result.ErrorMessage));
            Assert.AreEqual(targetHeadBefore, target.HeadCommit, "No commit must be created when the patch conflicts.");
        }
        finally
        {
            DeleteDirectory(destination);
        }
    }

    [TestMethod]
    public async Task ApplySeries_RequiresExistingRepositoryAndPatchFile()
    {
        using var target = new TempGitRepository();
        string destination = CreateTempDirectory();
        try
        {
            await Assert.ThrowsExactlyAsync<DirectoryNotFoundException>(
                () => GitReplayService.ApplySeriesAsync(Path.Combine(destination, "missing"), Path.Combine(destination, "nope.mbox")));

            await Assert.ThrowsExactlyAsync<FileNotFoundException>(
                () => GitReplayService.ApplySeriesAsync(target.Path, Path.Combine(destination, "nope.mbox")));
        }
        finally
        {
            DeleteDirectory(destination);
        }
    }

    [TestMethod]
    public async Task ApplySeries_NonRepositoryDirectory_Throws()
    {
        string plainDirectory = CreateTempDirectory();
        string mboxPath = Path.Combine(plainDirectory, "series.mbox");
        try
        {
            File.WriteAllText(mboxPath, "not a real patch\n");

            await Assert.ThrowsExactlyAsync<InvalidOperationException>(
                () => GitReplayService.ApplySeriesAsync(plainDirectory, mboxPath));
        }
        finally
        {
            DeleteDirectory(plainDirectory);
        }
    }

    [TestMethod]
    public async Task ApplySeries_WithMergeCommit_ReplaysSideBranchContent()
    {
        using var source = new TempGitRepository();
        using var target = new TempGitRepository();

        source.WriteText("base.txt", "base\n");
        source.Commit("base commit");
        source.WriteText("main.txt", "main\n");
        string firstSeriesCommit = source.Commit("feat: main work");

        source.RunGit("switch", "-c", "side");
        source.WriteText("side.txt", "side\n");
        source.Commit("feat: side work");
        source.RunGit("switch", "main");
        source.RunGit("merge", "--no-ff", "-m", "merge: bring side work", "side");

        target.WriteText("base.txt", "base\n");
        target.Commit("base commit");

        string destination = CreateTempDirectory();
        string mboxPath = Path.Combine(destination, GitService.PatchFileName);
        try
        {
            await GitService.ExportCommitSeriesAsync(source.Path, firstSeriesCommit, destination);

            ReplayResult result = await GitReplayService.ApplySeriesAsync(target.Path, mboxPath);

            Assert.IsTrue(result.Success, result.ErrorMessage);

            // Sibling commits of a merge have no defined relative order, so only the set of
            // subjects and the resulting tree are asserted here.
            string[] subjects = target.Subjects("HEAD");
            Assert.AreEqual("base commit", subjects[0]);
            CollectionAssert.AreEquivalent(
                new[] { "base commit", "feat: main work", "feat: side work" },
                subjects);
            Assert.AreEqual(string.Empty, target.StatusPorcelain);
            Assert.IsTrue(File.Exists(target.FullPath("side.txt")), "Side-branch content must not be lost.");
            Assert.AreEqual(
                string.Join("\n", source.WorkingTreeFiles()),
                string.Join("\n", target.WorkingTreeFiles()));
        }
        finally
        {
            DeleteDirectory(destination);
        }
    }

    [TestMethod]
    public async Task ApplySeries_AllowDirtyWorkingTree_AppliesAnyway()
    {
        using var source = new TempGitRepository();
        using var target = new TempGitRepository();

        source.WriteText("base.txt", "base\n");
        source.Commit("base commit");
        source.WriteText("added.txt", "added\n");
        string firstSeriesCommit = source.Commit("feat: add file");

        target.WriteText("base.txt", "base\n");
        target.Commit("base commit");
        target.WriteText("scratch.txt", "work in progress\n");

        string destination = CreateTempDirectory();
        string mboxPath = Path.Combine(destination, GitService.PatchFileName);
        try
        {
            await GitService.ExportCommitSeriesAsync(source.Path, firstSeriesCommit, destination);

            ReplayResult result = await GitReplayService.ApplySeriesAsync(
                target.Path,
                mboxPath,
                new ReplayOptions { AllowDirtyWorkingTree = true });

            Assert.IsTrue(result.Success, result.ErrorMessage);
            Assert.IsTrue(File.Exists(target.FullPath("added.txt")));
            Assert.IsTrue(File.Exists(target.FullPath("scratch.txt")), "Untracked work must be left untouched.");
        }
        finally
        {
            DeleteDirectory(destination);
        }
    }

    private static string CreateTempDirectory()
    {
        string path = Path.Combine(Path.GetTempPath(), "GitPngReplay_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(path);
        return path;
    }

    private static void DeleteDirectory(string path)
    {
        if (Directory.Exists(path))
            Directory.Delete(path, recursive: true);
    }
}

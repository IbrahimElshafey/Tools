using GitPngTool.Models;
using GitPngTool.Services;
using GitPngTool.Tests.Support;
using System.IO;
using System.Text.Json;

namespace GitPngTool.Tests;

/// <summary>
/// Tests for the export side of the pipeline: reading a commit range and turning it into a
/// git format-patch series plus a JSON manifest.
/// </summary>
[TestClass]
public sealed class GitSeriesExportTests
{
    [TestMethod]
    public async Task ExportCommitSeries_WritesPatchSeriesAndManifest()
    {
        using var repo = new TempGitRepository();

        repo.WriteText("a.txt", "1\n");
        repo.Commit("base commit");
        repo.WriteText("a.txt", "2\n");
        string firstSeriesCommit = repo.Commit("feat: change a");
        repo.WriteText("b.txt", "3\n");
        repo.Commit("feat: add b", "explaining the change");

        string destination = CreateTempDirectory();
        try
        {
            CommitExportManifest manifest = await GitService.ExportCommitSeriesAsync(repo.Path, firstSeriesCommit, destination);

            string patchPath = Path.Combine(destination, GitService.PatchFileName);
            string manifestPath = Path.Combine(destination, GitService.ManifestFileName);
            Assert.IsTrue(File.Exists(patchPath), "series.mbox must be written.");
            Assert.IsTrue(File.Exists(manifestPath), "export-manifest.json must be written.");

            Assert.AreEqual(1, manifest.SchemaVersion);
            Assert.AreEqual("GitPngTool", manifest.Tool);
            Assert.AreEqual(repo.Path, manifest.SourceRepository);
            Assert.AreEqual("main", manifest.SourceBranch);
            Assert.AreEqual(firstSeriesCommit, manifest.BaseCommit);
            Assert.AreEqual(repo.HeadCommit, manifest.TipCommit);
            Assert.IsFalse(manifest.IsRootSeries);
            Assert.IsFalse(manifest.ContainsMergeCommits);
            Assert.AreEqual(GitService.PatchFileName, manifest.PatchFile);

            CollectionAssert.AreEqual(
                new[] { "feat: change a", "feat: add b" },
                manifest.Commits.Select(commit => commit.Subject).ToArray());

            CommitExportEntry firstEntry = manifest.Commits[0];
            Assert.AreEqual(firstSeriesCommit, firstEntry.Hash);
            Assert.IsTrue(firstEntry.Hash.StartsWith(firstEntry.ShortHash, StringComparison.Ordinal));
            Assert.AreEqual("GitPng Test", firstEntry.AuthorName);
            Assert.AreEqual("gitpng@example.com", firstEntry.AuthorEmail);
            Assert.IsNotNull(firstEntry.AuthorDate);

            string patchText = File.ReadAllText(patchPath);
            int patchCount = patchText
                .Split('\n')
                .Count(line => line.StartsWith("From ", StringComparison.Ordinal) && line.Contains(" Mon Sep 17 00:00:00 2001", StringComparison.Ordinal));
            Assert.AreEqual(2, patchCount, "One patch per commit is expected.");
            StringAssert.Contains(patchText, "Subject: [PATCH 1/2] feat: change a");
            StringAssert.Contains(patchText, "Subject: [PATCH 2/2] feat: add b");

            var reloaded = JsonSerializer.Deserialize<CommitExportManifest>(File.ReadAllText(manifestPath));
            Assert.IsNotNull(reloaded);
            Assert.AreEqual(manifest.TipCommit, reloaded!.TipCommit);
            Assert.AreEqual(2, reloaded.Commits.Count);
        }
        finally
        {
            DeleteDirectory(destination);
        }
    }

    [TestMethod]
    public async Task ExportCommitSeries_WithMergeCommit_IncludesSideBranchCommitsAndFlagsMerges()
    {
        using var repo = new TempGitRepository();

        repo.WriteText("base.txt", "base\n");
        repo.Commit("base commit");
        repo.WriteText("main.txt", "main\n");
        string firstSeriesCommit = repo.Commit("feat: main work");

        repo.RunGit("switch", "-c", "side");
        repo.WriteText("side.txt", "side\n");
        repo.Commit("feat: side work");
        repo.RunGit("switch", "main");
        repo.RunGit("merge", "--no-ff", "-m", "merge: bring side work", "side");
        repo.WriteText("after.txt", "after\n");
        repo.Commit("feat: after merge");

        string destination = CreateTempDirectory();
        try
        {
            CommitExportManifest manifest = await GitService.ExportCommitSeriesAsync(repo.Path, firstSeriesCommit, destination);

            Assert.AreEqual(1, manifest.MergeCommitCount);
            Assert.IsTrue(manifest.ContainsMergeCommits, "The range contains a merge commit.");
            CollectionAssert.AreEqual(
                new[] { "feat: main work", "feat: side work", "feat: after merge" },
                manifest.Commits.Select(commit => commit.Subject).ToArray());

            string patchText = File.ReadAllText(Path.Combine(destination, GitService.PatchFileName));
            Assert.IsFalse(patchText.Contains("merge: bring side work", StringComparison.Ordinal), "Merge commits are not exported as patches.");
            StringAssert.Contains(patchText, "side.txt", "The side-branch change must be part of the series.");
        }
        finally
        {
            DeleteDirectory(destination);
        }
    }

    [TestMethod]
    public async Task GetCommitRange_ThrowsWhenStartIsNotAnAncestorOfTip()
    {
        using var repo = new TempGitRepository();

        repo.WriteText("a.txt", "1\n");
        repo.Commit("first");
        repo.WriteText("b.txt", "2\n");
        repo.Commit("second");

        repo.RunGit("switch", "-c", "side");
        repo.WriteText("side.txt", "side\n");
        string sideCommit = repo.Commit("side work");
        repo.RunGit("switch", "main");
        repo.WriteText("c.txt", "3\n");
        repo.Commit("third");

        var exception = await Assert.ThrowsExactlyAsync<InvalidOperationException>(
            () => GitService.GetCommitRangeAsync(repo.Path, sideCommit, repo.HeadCommit));

        StringAssert.Contains(exception.Message, "is not the oldest commit");
    }

    [TestMethod]
    public async Task GetCommitRange_ThrowsForUnknownCommit()
    {
        using var repo = new TempGitRepository();
        repo.WriteText("a.txt", "1\n");
        repo.Commit("first");

        await Assert.ThrowsExactlyAsync<InvalidOperationException>(
            () => GitService.GetCommitRangeAsync(repo.Path, "0000000000000000000000000000000000000000"));
    }

    private static string CreateTempDirectory()
    {
        string path = Path.Combine(Path.GetTempPath(), "GitPngExport_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(path);
        return path;
    }

    private static void DeleteDirectory(string path)
    {
        if (Directory.Exists(path))
            Directory.Delete(path, recursive: true);
    }
}

using GitPngTool.Models;
using GitPngTool.Services;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System.IO;

namespace GitPngTool.Tests;

[TestClass]
public sealed class CommitTransferTests
{
    [TestMethod]
    public void MoveCommitsBetweenRepositories_PreservesMessagesAndTrees()
    {
        using var source = new TestRepository();

        source.WriteFile("docs/readme.md", "# Readme\n");
        source.WriteFile("src/app.txt", "one\n");
        source.Commit("Add docs and app");

        source.WriteFile("src/app.txt", "one\ntwo\n");
        source.WriteFile("docs/How-to-build.md", "build\n");
        source.Commit("Update app and add guide");

        source.Run("mv", "docs/How-to-build.md", "docs/How-to-build-v2.md");
        source.Commit("Rename guide");

        source.Run("rm", "-q", "src/app.txt");
        source.WriteBytes("assets/logo.bin", TestPipeline.CreateBinaryPayload(2048));
        source.Commit("Delete app and add binary");

        source.WriteFile("docs/readme.md", "# Readme v2\n");
        source.Commit("Update docs");

        List<string> sourceCommits = source.GetCommitHashes();
        List<string> sourceTrees = sourceCommits.Select(source.GetTreeHash).ToList();
        List<string> sourceMessages = source.GetCommitMessages();
        Assert.AreEqual(5, sourceCommits.Count);

        (string workDirectory, _, _, string pngPath) = TestPipeline.Encode(source.Path);

        try
        {
            string restoredStaging = TestPipeline.Decode(pngPath, workDirectory);

            using var target = new TestRepository();
            RestoreReport report = RestoreService.Restore(restoredStaging, new RestoreOptions
            {
                TargetDirectory = target.Path,
                Mode = RestoreMode.GitCommits,
                VerifyHashes = true
            });

            Assert.AreEqual(5, report.CommitsApplied);
            Assert.AreEqual(0, report.FilesSkipped);
            Assert.AreEqual(0, report.TreeMismatches.Count, string.Join("; ", report.TreeMismatches));

            List<string> targetCommits = target.GetCommitHashes();
            Assert.AreEqual(sourceCommits.Count, targetCommits.Count, "Commit count must match.");
            CollectionAssert.AreEqual(sourceMessages, target.GetCommitMessages(), "Commit messages must match in order.");
            CollectionAssert.AreEqual(sourceTrees, targetCommits.Select(target.GetTreeHash).ToList(), "Every replayed tree must match the source tree.");
        }
        finally
        {
            TestPipeline.TryDeleteDirectory(workDirectory);
        }
    }

    [TestMethod]
    public void SameFileUpdatedInMultipleCommits_UsesDistinctIdsPerContent()
    {
        using var repo = new TestRepository();

        repo.WriteFile("f.txt", "v1\n");
        repo.Commit("c1");
        repo.WriteFile("f.txt", "v2\n");
        repo.Commit("c2");
        repo.WriteFile("f.txt", "v3\n");
        repo.Commit("c3");
        repo.WriteFile("f.txt", "v2\n");
        repo.Commit("c4");

        string workDirectory = TestPipeline.CreateTempDirectory();
        try
        {
            string staging = Path.Combine(workDirectory, "staging");
            GitPngExportResult export = GitService.ExportCommitRange(repo.Path, null, "HEAD", staging, "repo");

            List<ManifestCommit> commits = export.Manifest.Commits;
            Assert.AreEqual(4, commits.Count);

            // Three distinct contents (v1, v2, v3) => three stored blobs; v2 is reused by the revert commit.
            Assert.AreEqual(3, export.Manifest.Files.Count);

            int id1 = commits[0].AddedFiles.Single().FileId;
            int id2 = commits[1].UpdatedFiles.Single().FileId;
            int id3 = commits[2].UpdatedFiles.Single().FileId;
            int id4 = commits[3].UpdatedFiles.Single().FileId;

            Assert.AreNotEqual(id1, id2);
            Assert.AreNotEqual(id2, id3);
            Assert.AreNotEqual(id1, id3);
            Assert.AreEqual(id2, id4, "Reverting to identical content should reuse the same FileId.");
        }
        finally
        {
            TestPipeline.TryDeleteDirectory(workDirectory);
        }
    }

    [TestMethod]
    public void Restore_WorkingTree_WritesFilesAndAppliesDeletions()
    {
        using var repo = new TestRepository();

        repo.WriteFile("a.txt", "a1");
        repo.Commit("add a");
        repo.WriteFile("b.txt", "b1");
        repo.Commit("add b");
        repo.Run("rm", "-q", "a.txt");
        repo.Commit("remove a");

        (string workDirectory, _, _, string pngPath) = TestPipeline.Encode(repo.Path);

        try
        {
            string restoredStaging = TestPipeline.Decode(pngPath, workDirectory);
            string targetDirectory = Path.Combine(workDirectory, "target");
            Directory.CreateDirectory(targetDirectory);

            RestoreReport report = RestoreService.Restore(restoredStaging, new RestoreOptions
            {
                TargetDirectory = targetDirectory,
                Mode = RestoreMode.WorkingTree,
                ApplyDeletions = true,
                VerifyHashes = true
            });

            Assert.AreEqual(3, report.CommitsApplied);
            Assert.IsFalse(File.Exists(Path.Combine(targetDirectory, "a.txt")), "Deleted file must not be restored.");
            Assert.IsTrue(File.Exists(Path.Combine(targetDirectory, "b.txt")));
            Assert.AreEqual("b1", File.ReadAllText(Path.Combine(targetDirectory, "b.txt")));
        }
        finally
        {
            TestPipeline.TryDeleteDirectory(workDirectory);
        }
    }

    [TestMethod]
    public void Restore_DryRun_DoesNotWriteAnything()
    {
        using var repo = new TestRepository();
        repo.WriteFile("a.txt", "a1");
        repo.Commit("add a");

        (string workDirectory, _, _, string pngPath) = TestPipeline.Encode(repo.Path);

        try
        {
            string restoredStaging = TestPipeline.Decode(pngPath, workDirectory);
            string targetDirectory = Path.Combine(workDirectory, "target");

            RestoreReport report = RestoreService.Restore(restoredStaging, new RestoreOptions
            {
                TargetDirectory = targetDirectory,
                Mode = RestoreMode.WorkingTree,
                DryRun = true
            });

            Assert.IsTrue(report.DryRun);
            Assert.AreEqual(1, report.CommitsApplied);
            Assert.IsFalse(File.Exists(Path.Combine(targetDirectory, "a.txt")));
        }
        finally
        {
            TestPipeline.TryDeleteDirectory(workDirectory);
        }
    }
}

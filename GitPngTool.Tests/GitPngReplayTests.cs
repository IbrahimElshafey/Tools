using GitPngTool.Services;
using GitPngTool.Tests.Support;
using System.IO;

namespace GitPngTool.Tests;

/// <summary>
/// End-to-end tests that pack a commit range into a single PNG in one repository and replay it
/// with git am into a second, completely separate repository.
/// </summary>
[TestClass]
public sealed class GitPngReplayTests
{
    [TestMethod]
    public async Task EncodeAndDecode_AcrossTwoSeparateRepositories_ReplaysCommitsInOrder()
    {
        using var source = new TempGitRepository();
        using var target = new TempGitRepository();

        // Source: base history on main, then a feature series on an "offline" branch.
        source.WriteText("README.md", "base\n");
        source.WriteText("src/app.txt", "v1\n");
        source.Commit("initial commit");

        source.RunGit("switch", "-c", "offline");

        source.WriteText("src/app.txt", "v2\n");
        string firstSeriesCommit = source.Commit("feat: update app");

        source.WriteText("docs/guide.md", "guide\n");
        source.Commit("docs: add guide", "body line 1\nbody line 2");

        source.RunGit("mv", "src/app.txt", "src/renamed.txt");
        source.Commit("refactor: rename app");

        source.RunGit("rm", "src/renamed.txt");
        source.Commit("chore: remove renamed");

        byte[] binaryContent = { 0x00, 0x01, 0x02, 0xFF, 0xFE, 0x00, 0x0A, 0x0D };
        source.WriteBytes("assets/logo.bin", binaryContent);
        source.Commit("feat: add binary asset");

        source.CommitEmpty("chore: empty commit");

        source.WriteText("src/unicode.txt", "مرحبا بالعالم\n");
        source.Commit("feat: إضافة نص عربي");

        string[] expectedSubjects =
        {
            "feat: update app",
            "docs: add guide",
            "refactor: rename app",
            "chore: remove renamed",
            "feat: add binary asset",
            "chore: empty commit",
            "feat: إضافة نص عربي"
        };

        // Target: a completely separate repository (independent .git, no shared objects)
        // that starts from the same file state as the source's base commit.
        target.WriteText("README.md", "base\n");
        target.WriteText("src/app.txt", "v1\n");
        target.Commit("initial commit");
        string targetBase = target.HeadCommit;

        Assert.AreNotEqual(source.HeadCommit, target.HeadCommit, "The repositories must not share history.");

        string pngPath = CreateTempPngPath();
        try
        {
            EncodeResult encode = await EncodeService.EncodeToPngAsync(source.Path, firstSeriesCommit, pngPath);

            Assert.AreEqual(expectedSubjects.Length, encode.Manifest.Commits.Count);
            Assert.AreEqual(firstSeriesCommit, encode.Manifest.BaseCommit);
            Assert.AreEqual("offline", encode.Manifest.SourceBranch);
            Assert.IsFalse(encode.Manifest.IsRootSeries);
            Assert.IsTrue(File.Exists(pngPath), "The encoder must produce a single PNG file.");

            DecodeResult decode = await DecodeService.DecodeFromPngAsync(
                pngPath,
                target.Path,
                new ReplayOptions { NewBranchName = "applied-series" });

            Assert.IsTrue(decode.UsedCommitSeries, "The payload must be detected as a commit series.");
            Assert.IsNotNull(decode.Replay);
            Assert.IsTrue(decode.Replay!.Success, decode.Replay.ErrorMessage);
            Assert.AreEqual(expectedSubjects.Length, decode.Replay.AppliedCommitCount);

            Assert.AreEqual("applied-series", target.RunGit("rev-parse", "--abbrev-ref", "HEAD").Trim());
            AssertSequenceEqual(expectedSubjects, target.Subjects($"{targetBase}..HEAD"));
            Assert.AreEqual(string.Empty, target.StatusPorcelain, "The working tree must be clean after replay.");

            AssertFileTreesEqual(source, target);

            Assert.AreEqual(
                Convert.ToHexString(binaryContent),
                Convert.ToHexString(File.ReadAllBytes(target.FullPath("assets/logo.bin"))),
                "Binary content must survive the round trip.");

            Assert.IsFalse(
                target.WorkingTreeFiles().Contains("src/renamed.txt"),
                "The deleted file must not exist after replay.");

            string guideBody = target.RunGit("log", "-n", "1", "--format=%B", "--grep=docs: add guide");
            StringAssert.Contains(guideBody, "body line 1");
            StringAssert.Contains(guideBody, "body line 2");
        }
        finally
        {
            if (File.Exists(pngPath)) File.Delete(pngPath);
        }
    }

    [TestMethod]
    public async Task RootSeries_AppliesIntoEmptySeparateRepository()
    {
        using var source = new TempGitRepository();
        using var target = new TempGitRepository();

        source.RunGit("switch", "--orphan", "offline");
        source.WriteText("a.txt", "a\n");
        string firstCommit = source.Commit("root: add a");
        source.WriteText("b.txt", "b\n");
        source.Commit("root: add b");

        string pngPath = CreateTempPngPath();
        try
        {
            EncodeResult encode = await EncodeService.EncodeToPngAsync(source.Path, firstCommit, pngPath);

            Assert.IsTrue(encode.Manifest.IsRootSeries);
            Assert.AreEqual(2, encode.Manifest.Commits.Count);

            DecodeResult decode = await DecodeService.DecodeFromPngAsync(pngPath, target.Path);

            Assert.IsNotNull(decode.Replay);
            Assert.IsTrue(decode.Replay!.Success, decode.Replay.ErrorMessage);
            AssertSequenceEqual(new[] { "root: add a", "root: add b" }, target.Subjects("HEAD"));
            Assert.AreEqual(string.Empty, target.StatusPorcelain);
            Assert.IsTrue(File.Exists(target.FullPath("a.txt")));
            Assert.IsTrue(File.Exists(target.FullPath("b.txt")));
        }
        finally
        {
            if (File.Exists(pngPath)) File.Delete(pngPath);
        }
    }

    [TestMethod]
    public async Task Decode_RefusesDirtyTargetRepository()
    {
        using var source = new TempGitRepository();
        using var target = new TempGitRepository();

        source.WriteText("file.txt", "base\n");
        source.Commit("base");
        source.WriteText("file.txt", "changed\n");
        string firstCommit = source.Commit("change file");

        target.WriteText("file.txt", "base\n");
        target.Commit("base");
        target.WriteText("file.txt", "uncommitted\n");

        string pngPath = CreateTempPngPath();
        try
        {
            await EncodeService.EncodeToPngAsync(source.Path, firstCommit, pngPath);

            await Assert.ThrowsExactlyAsync<InvalidOperationException>(
                () => DecodeService.DecodeFromPngAsync(pngPath, target.Path));

            Assert.AreEqual("uncommitted\n", File.ReadAllText(target.FullPath("file.txt")));
            Assert.AreEqual("base", target.Subjects("HEAD")[0]);
        }
        finally
        {
            if (File.Exists(pngPath)) File.Delete(pngPath);
        }
    }

    [TestMethod]
    public async Task Decode_LegacyPayloadWithoutCommitSeries_ExtractsFilesAndRunsDeleteScript()
    {
        using var target = new TempGitRepository();
        target.WriteText("old.txt", "obsolete\n");
        target.Commit("base");
        string headBefore = target.HeadCommit;

        string payloadDir = Path.Combine(Path.GetTempPath(), "GitPngLegacy_" + Guid.NewGuid().ToString("N"));
        string payloadBrotli = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N") + ".br");
        string pngPath = CreateTempPngPath();

        try
        {
            Directory.CreateDirectory(payloadDir);
            File.WriteAllText(Path.Combine(payloadDir, "legacy.txt"), "legacy payload\n");
            File.WriteAllText(
                Path.Combine(payloadDir, "delete_files.ps1"),
                "Remove-Item -Path (Join-Path -Path $PSScriptRoot -ChildPath \"old.txt\") -Force -ErrorAction SilentlyContinue\n");

            CompressionService.CompressDirectoryToBrotli(payloadDir, payloadBrotli);
            PngNoiseEncoder.EncodeToNoise(payloadBrotli, pngPath);

            DecodeResult decode = await DecodeService.DecodeFromPngAsync(pngPath, target.Path);

            Assert.IsFalse(decode.UsedCommitSeries, "A payload without series.mbox must use the legacy path.");
            Assert.IsTrue(File.Exists(target.FullPath("legacy.txt")));
            Assert.IsFalse(File.Exists(target.FullPath("old.txt")), "delete_files.ps1 must remove the obsolete file.");
            Assert.AreEqual(headBefore, target.HeadCommit, "Legacy extraction must not create commits.");
        }
        finally
        {
            if (File.Exists(pngPath)) File.Delete(pngPath);
            if (File.Exists(payloadBrotli)) File.Delete(payloadBrotli);
            if (Directory.Exists(payloadDir)) Directory.Delete(payloadDir, recursive: true);
        }
    }

    [TestMethod]
    public async Task GetCommitRange_ReturnsOldestFirst_AndHandlesRootCommit()
    {
        using var repo = new TempGitRepository();

        repo.WriteText("a.txt", "1\n");
        string rootCommit = repo.Commit("first");
        repo.WriteText("b.txt", "2\n");
        repo.Commit("second");
        repo.WriteText("c.txt", "3\n");
        repo.Commit("third");

        var fromRoot = await GitService.GetCommitRangeAsync(repo.Path, rootCommit);
        AssertSequenceEqual(new[] { "first", "second", "third" }, fromRoot.Select(commit => commit.Message).ToList());

        var tail = await GitService.GetCommitRangeAsync(repo.Path, fromRoot[1].FullHash);
        AssertSequenceEqual(new[] { "second", "third" }, tail.Select(commit => commit.Message).ToList());

        Assert.AreEqual(repo.HeadCommit, fromRoot[^1].FullHash);
    }

    private static string CreateTempPngPath() =>
        Path.Combine(Path.GetTempPath(), "GitPngTest_" + Guid.NewGuid().ToString("N") + ".png");

    private static void AssertFileTreesEqual(TempGitRepository source, TempGitRepository target)
    {
        string[] sourceFiles = source.WorkingTreeFiles();
        string[] targetFiles = target.WorkingTreeFiles();
        AssertSequenceEqual(sourceFiles, targetFiles);

        foreach (string file in sourceFiles)
        {
            byte[] expected = File.ReadAllBytes(source.FullPath(file));
            byte[] actual = File.ReadAllBytes(target.FullPath(file));
            Assert.AreEqual(Convert.ToHexString(expected), Convert.ToHexString(actual), $"Content mismatch for '{file}'.");
        }
    }

    private static void AssertSequenceEqual(IReadOnlyList<string> expected, IReadOnlyList<string> actual) =>
        Assert.AreEqual(string.Join("\n", expected), string.Join("\n", actual));
}

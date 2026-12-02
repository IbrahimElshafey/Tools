using GitPngTool.Models;
using GitPngTool.Services;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System.IO;
using System.Security.Cryptography;

namespace GitPngTool.Tests;

[TestClass]
public sealed class PngPayloadTests
{
    [TestMethod]
    public void EncodePayloadFile_RoundTripsAcrossMultipleParts()
    {
        string workDirectory = TestPipeline.CreateTempDirectory();
        try
        {
            string payloadPath = Path.Combine(workDirectory, "payload.bin");
            byte[] original = TestPipeline.CreateBinaryPayload(1000);
            File.WriteAllBytes(payloadPath, original);

            IReadOnlyList<string> parts = PngNoiseEncoder.EncodePayloadFile(
                payloadPath,
                Path.Combine(workDirectory, "multi.png"),
                maxPartBytes: 128);

            Assert.AreEqual(8, parts.Count, "1000 bytes at 128 bytes per part requires 8 images.");

            string decodedPath = Path.Combine(workDirectory, "decoded.bin");

            // Any part must be able to resolve its siblings.
            PngNoiseEncoder.DecodePayloadToFile(parts[3], decodedPath);
            CollectionAssert.AreEqual(original, File.ReadAllBytes(decodedPath));
        }
        finally
        {
            TestPipeline.TryDeleteDirectory(workDirectory);
        }
    }

    [TestMethod]
    public void DecodePayloadToFile_RejectsImagesWithoutHeader()
    {
        string workDirectory = TestPipeline.CreateTempDirectory();
        try
        {
            string payloadPath = Path.Combine(workDirectory, "payload.bin");
            File.WriteAllBytes(payloadPath, TestPipeline.CreateBinaryPayload(512));

            string singlePng = Path.Combine(workDirectory, "single.png");
            PngNoiseEncoder.EncodePayloadFile(payloadPath, singlePng);

            // Strip the header by flipping the magic bytes.
            using (var bitmap = new System.Drawing.Bitmap(singlePng))
            {
                bitmap.SetPixel(0, 0, System.Drawing.Color.Black);
                bitmap.Save(Path.Combine(workDirectory, "corrupt.png"), System.Drawing.Imaging.ImageFormat.Png);
            }

            Assert.ThrowsExactly<InvalidDataException>(() =>
                PngNoiseEncoder.DecodePayloadToFile(Path.Combine(workDirectory, "corrupt.png"), Path.Combine(workDirectory, "out.bin")));
        }
        finally
        {
            TestPipeline.TryDeleteDirectory(workDirectory);
        }
    }

    [TestMethod]
    public void Restore_RejectsPathTraversalEntries()
    {
        string stagingDirectory = TestPipeline.CreateTempDirectory();
        string targetDirectory = TestPipeline.CreateTempDirectory();

        try
        {
            byte[] content = { 1, 2, 3 };
            File.WriteAllBytes(Path.Combine(stagingDirectory, ManifestService.GetBlobFileName(1)), content);

            var manifest = new GitPngManifest();
            manifest.Files["1"] = new ManifestFileInfo
            {
                Length = content.Length,
                Sha256 = Convert.ToHexString(SHA256.HashData(content)).ToLowerInvariant()
            };
            manifest.Commits.Add(new ManifestCommit
            {
                Index = 0,
                CommitHash = "0000000",
                CommitMessage = "malicious",
                AddedFiles =
                {
                    new ManifestAddedFile { FilePath = "../evil.txt", FileId = 1 }
                }
            });

            ManifestService.WriteManifest(stagingDirectory, manifest);

            Assert.ThrowsExactly<InvalidDataException>(() => RestoreService.Restore(stagingDirectory, new RestoreOptions
            {
                TargetDirectory = targetDirectory,
                Mode = RestoreMode.WorkingTree,
                VerifyHashes = true
            }));

            Assert.IsFalse(File.Exists(Path.Combine(Path.GetDirectoryName(targetDirectory)!, "evil.txt")));
        }
        finally
        {
            TestPipeline.TryDeleteDirectory(stagingDirectory);
            TestPipeline.TryDeleteDirectory(targetDirectory);
        }
    }

    [TestMethod]
    public void Restore_FailsWhenBlobHashDoesNotMatch()
    {
        string stagingDirectory = TestPipeline.CreateTempDirectory();
        string targetDirectory = TestPipeline.CreateTempDirectory();

        try
        {
            File.WriteAllBytes(Path.Combine(stagingDirectory, ManifestService.GetBlobFileName(1)), new byte[] { 9, 9, 9 });

            var manifest = new GitPngManifest();
            manifest.Files["1"] = new ManifestFileInfo
            {
                Length = 3,
                Sha256 = new string('0', 64)
            };
            manifest.Commits.Add(new ManifestCommit
            {
                Index = 0,
                CommitHash = "0000000",
                CommitMessage = "tampered",
                AddedFiles =
                {
                    new ManifestAddedFile { FilePath = "safe.txt", FileId = 1 }
                }
            });

            ManifestService.WriteManifest(stagingDirectory, manifest);

            Assert.ThrowsExactly<InvalidDataException>(() => RestoreService.Restore(stagingDirectory, new RestoreOptions
            {
                TargetDirectory = targetDirectory,
                Mode = RestoreMode.WorkingTree,
                VerifyHashes = true
            }));
        }
        finally
        {
            TestPipeline.TryDeleteDirectory(stagingDirectory);
            TestPipeline.TryDeleteDirectory(targetDirectory);
        }
    }

    [TestMethod]
    public void Manifest_RoundTripsThroughJson()
    {
        string directory = TestPipeline.CreateTempDirectory();
        try
        {
            var manifest = new GitPngManifest
            {
                SourceRepository = "repo",
                BaseCommit = "aaa",
                EndCommit = "bbb"
            };
            manifest.Files["1001"] = new ManifestFileInfo { Length = 812, Sha256 = new string('a', 64) };
            manifest.Commits.Add(new ManifestCommit
            {
                Index = 0,
                CommitHash = "ccc",
                TreeHash = "ddd",
                CommitMessage = "Update Docs",
                AuthorName = "Author",
                AuthorEmail = "author@example.com",
                AuthorDate = DateTimeOffset.Parse("2026-12-01T09:00:00+03:00"),
                AddedFiles = { new ManifestAddedFile { FilePath = "docs/readme-v2.md", FileId = 1001 } },
                DeletedFiles = { new ManifestDeletedFile { FilePath = "docs/readme-v1.md" } },
                UpdatedFiles = { new ManifestUpdatedFile { FilePath = "docs/How-to-build.md", FileId = 1001 } }
            });

            ManifestService.WriteManifest(directory, manifest);
            GitPngManifest loaded = ManifestService.ReadManifest(directory);

            Assert.AreEqual(GitPngManifest.CurrentSchemaVersion, loaded.SchemaVersion);
            Assert.AreEqual("Update Docs", loaded.Commits.Single().CommitMessage);
            Assert.AreEqual("docs/readme-v2.md", loaded.Commits.Single().AddedFiles.Single().FilePath);
            Assert.AreEqual(1001, loaded.Commits.Single().AddedFiles.Single().FileId);
            Assert.AreEqual(812, loaded.Files["1001"].Length);
            Assert.AreEqual(0, ManifestService.Validate(loaded).Count);
        }
        finally
        {
            TestPipeline.TryDeleteDirectory(directory);
        }
    }
}

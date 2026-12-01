using GitPngTool.Models;
using System.IO;

namespace GitPngTool.Services;

public sealed class EncodeResult
{
    public required CommitExportManifest Manifest { get; init; }
    public required string PngPath { get; init; }
}

/// <summary>
/// Encode pipeline: Git commit range → patch series (mbox + manifest) → ZIP → Brotli → one PNG.
/// </summary>
public static class EncodeService
{
    public static async Task<EncodeResult> EncodeToPngAsync(
        string repoPath,
        string startCommit,
        string outputPngPath,
        string tip = "HEAD",
        Action<string>? log = null,
        CancellationToken cancellationToken = default)
    {
        string tempDir = Path.Combine(Path.GetTempPath(), "GitPngExport_" + Guid.NewGuid().ToString("N"));
        string payloadPath = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N") + ".br");

        try
        {
            Directory.CreateDirectory(tempDir);

            log?.Invoke($"Exporting commit series starting at {startCommit}...");
            CommitExportManifest manifest = await GitService
                .ExportCommitSeriesAsync(repoPath, startCommit, tempDir, tip, cancellationToken)
                .ConfigureAwait(false);

            log?.Invoke($"Exported {manifest.Commits.Count} commit(s) as a single patch series.");
            if (manifest.ContainsMergeCommits)
                log?.Invoke(
                    $"Warning: {manifest.MergeCommitCount} merge commit(s) cannot be replayed as merges; " +
                    "their side-branch commits are included instead.");

            log?.Invoke("Compressing payload...");
            await Task.Run(() => CompressionService.CompressDirectoryToBrotli(tempDir, payloadPath), cancellationToken).ConfigureAwait(false);

            log?.Invoke("Encoding PNG image...");
            await Task.Run(() => PngNoiseEncoder.EncodeToNoise(payloadPath, outputPngPath), cancellationToken).ConfigureAwait(false);

            log?.Invoke("PNG image created.");
            return new EncodeResult { Manifest = manifest, PngPath = outputPngPath };
        }
        finally
        {
            if (File.Exists(payloadPath)) File.Delete(payloadPath);
            if (Directory.Exists(tempDir)) Directory.Delete(tempDir, true);
        }
    }
}

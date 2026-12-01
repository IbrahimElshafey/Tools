using GitPngTool.Models;
using System.IO;
using System.Text.Json;

namespace GitPngTool.Services;

public sealed class DecodeResult
{
    /// <summary>True when the payload was a commit series replayed with git am.</summary>
    public bool UsedCommitSeries { get; init; }

    /// <summary>Replay outcome; only set when <see cref="UsedCommitSeries"/> is true.</summary>
    public ReplayResult? Replay { get; init; }

    public CommitExportManifest? Manifest { get; init; }
}

/// <summary>
/// Decode pipeline: PNG → Brotli → ZIP → either replay a commit series (git am) or,
/// for legacy payloads, extract the files and run delete_files.ps1.
/// </summary>
public static class DecodeService
{
    public static async Task<DecodeResult> DecodeFromPngAsync(
        string pngPath,
        string targetRepoPath,
        ReplayOptions? options = null,
        Action<string>? log = null,
        CancellationToken cancellationToken = default)
    {
        if (!File.Exists(pngPath))
            throw new FileNotFoundException("PNG file not found.", pngPath);
        if (!Directory.Exists(targetRepoPath))
            throw new DirectoryNotFoundException($"Target repository not found: {targetRepoPath}");

        string tempBrotli = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N") + ".br");
        string tempZip = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N") + ".zip");
        string tempExtractDir = Path.Combine(Path.GetTempPath(), "GitPngDecode_" + Guid.NewGuid().ToString("N"));

        try
        {
            log?.Invoke("Decoding PNG image...");
            await Task.Run(() =>
            {
                PngNoiseEncoder.DecodeFromNoise(pngPath, tempBrotli);
                CompressionService.DecompressBrotliToZip(tempBrotli, tempZip);
                CompressionService.ExtractZip(tempZip, tempExtractDir);
            }, cancellationToken).ConfigureAwait(false);

            log?.Invoke("Decoded and decompressed payload.");

            string mboxPath = Path.Combine(tempExtractDir, GitService.PatchFileName);
            if (File.Exists(mboxPath))
            {
                CommitExportManifest? manifest = TryReadManifest(tempExtractDir);
                if (manifest != null)
                {
                    log?.Invoke($"Commit series contains {manifest.Commits.Count} commit(s) from branch '{manifest.SourceBranch}'.");
                    if (manifest.ContainsMergeCommits)
                        log?.Invoke(
                            $"Note: {manifest.MergeCommitCount} merge commit(s) are not recreated (git am cannot create merges); " +
                            "their side-branch commits are replayed instead so no content is lost.");
                }
                else
                {
                    log?.Invoke("Commit series found.");
                }

                ReplayResult replay = await GitReplayService
                    .ApplySeriesAsync(targetRepoPath, mboxPath, options, log, cancellationToken)
                    .ConfigureAwait(false);

                return new DecodeResult { UsedCommitSeries = true, Replay = replay, Manifest = manifest };
            }

            log?.Invoke("No commit series found. Falling back to legacy file extraction.");
            await Task.Run(() =>
            {
                CompressionService.ExtractZip(tempZip, targetRepoPath);
                PowerShellRunner.RunDeleteScriptIfPresent(targetRepoPath, log);
            }, cancellationToken).ConfigureAwait(false);

            return new DecodeResult { UsedCommitSeries = false };
        }
        finally
        {
            if (File.Exists(tempBrotli)) File.Delete(tempBrotli);
            if (File.Exists(tempZip)) File.Delete(tempZip);
            if (Directory.Exists(tempExtractDir)) Directory.Delete(tempExtractDir, true);
        }
    }

    private static CommitExportManifest? TryReadManifest(string directory)
    {
        string manifestPath = Path.Combine(directory, GitService.ManifestFileName);
        if (!File.Exists(manifestPath))
            return null;

        try
        {
            return JsonSerializer.Deserialize<CommitExportManifest>(File.ReadAllText(manifestPath));
        }
        catch (JsonException)
        {
            return null;
        }
    }
}

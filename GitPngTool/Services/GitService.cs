using GitPngTool.Models;
using System.Collections.Concurrent;
using System.IO;
using System.Text;
using System.Text.Json;

namespace GitPngTool.Services;

/// <summary>
/// High-performance Git service delivering parallelized async file exports, commit metadata extraction,
/// and patch-series generation (git format-patch) for replaying commits in another repository.
/// </summary>
public static class GitService
{
    public const string ManifestFileName = "export-manifest.json";
    public const string PatchFileName = "series.mbox";

    /// <summary>
    /// Reads the latest commits of a repository including hash, commit date, and message.
    /// </summary>
    public static async Task<List<CommitItem>> GetLatestCommitsAsync(string repoPath, int count = 100, CancellationToken cancellationToken = default)
    {
        await EnsureGitRepositoryAsync(repoPath, cancellationToken).ConfigureAwait(false);

        // Format: Hash, ISO Commit Date, Subject (tab-separated)
        string output = await RunGitForTextAsync(repoPath, $"log -{count} --format=\"%h%x09%cI%x09%s\"", cancellationToken).ConfigureAwait(false);
        var commits = new List<CommitItem>();

        foreach (string rawLine in output.Split('\n', StringSplitOptions.RemoveEmptyEntries))
        {
            string line = rawLine.Trim();
            if (line.Length == 0) continue;

            string[] parts = line.Split('\t', 3);

            commits.Add(new CommitItem
            {
                Hash = parts[0],
                Date = parts.Length > 1 && DateTimeOffset.TryParse(parts[1], out var date) ? date : null,
                Message = parts.Length > 2 ? parts[2] : string.Empty
            });
        }

        return commits;
    }

    /// <summary>
    /// Synchronous wrapper for GetLatestCommitsAsync.
    /// </summary>
    public static List<CommitItem> GetLatestCommits(string repoPath, int count = 100)
    {
        return GetLatestCommitsAsync(repoPath, count).GetAwaiter().GetResult();
    }

    /// <summary>
    /// Reads the commits of the range that starts at <paramref name="startCommit"/> and ends at
    /// <paramref name="tip"/>, ordered oldest first. When the start commit is a root commit the
    /// whole history reachable from the tip is returned. Merge commits are omitted because
    /// <c>git am</c> cannot recreate them; their side-branch commits are replayed instead so no
    /// file content is lost.
    /// </summary>
    public static async Task<List<CommitItem>> GetCommitRangeAsync(
        string repoPath,
        string startCommit,
        string tip = "HEAD",
        CancellationToken cancellationToken = default)
    {
        await EnsureGitRepositoryAsync(repoPath, cancellationToken).ConfigureAwait(false);

        var (start, tipHash, isRoot) = await ResolveRangeAsync(repoPath, startCommit, tip, cancellationToken).ConfigureAwait(false);
        await EnsureAncestorAsync(repoPath, start, tipHash, cancellationToken).ConfigureAwait(false);

        string range = isRoot ? tipHash : $"{start}^..{tipHash}";

        string output = await RunGitForTextAsync(
            repoPath,
            $"log --reverse --topo-order --no-merges --format=\"%H%x09%h%x09%an%x09%ae%x09%aI%x09%cI%x09%s\" {range}",
            cancellationToken).ConfigureAwait(false);

        var commits = new List<CommitItem>();

        foreach (string rawLine in output.Split('\n', StringSplitOptions.RemoveEmptyEntries))
        {
            string line = rawLine.TrimEnd('\r');
            if (line.Length == 0) continue;

            string[] parts = line.Split('\t', 7);
            commits.Add(new CommitItem
            {
                FullHash = parts[0],
                Hash = parts.Length > 1 ? parts[1] : parts[0],
                AuthorName = parts.Length > 2 ? parts[2] : string.Empty,
                AuthorEmail = parts.Length > 3 ? parts[3] : string.Empty,
                AuthorDate = parts.Length > 4 && DateTimeOffset.TryParse(parts[4], out var authorDate) ? authorDate : null,
                Date = parts.Length > 5 && DateTimeOffset.TryParse(parts[5], out var commitDate) ? commitDate : null,
                Message = parts.Length > 6 ? parts[6] : string.Empty
            });
        }

        if (commits.Count == 0)
            throw new InvalidOperationException($"No commits found for the range starting at '{startCommit}'.");

        return commits;
    }

    /// <summary>
    /// Exports the commit range as one mbox patch series (<c>git format-patch</c>) plus a JSON manifest,
    /// preserving commit order, messages, authors, binary changes, renames and deletions.
    /// </summary>
    public static async Task<CommitExportManifest> ExportCommitSeriesAsync(
        string repoPath,
        string startCommit,
        string destinationDir,
        string tip = "HEAD",
        CancellationToken cancellationToken = default)
    {
        await EnsureGitRepositoryAsync(repoPath, cancellationToken).ConfigureAwait(false);
        Directory.CreateDirectory(destinationDir);

        var commits = await GetCommitRangeAsync(repoPath, startCommit, tip, cancellationToken).ConfigureAwait(false);
        var (start, tipHash, isRoot) = await ResolveRangeAsync(repoPath, startCommit, tip, cancellationToken).ConfigureAwait(false);

        string range = isRoot ? tipHash : $"{start}^..{tipHash}";
        string rangeArguments = isRoot ? $"--root {tipHash}" : range;

        string mergeOutput = await RunGitForTextAsync(repoPath, $"rev-list --merges {range}", cancellationToken).ConfigureAwait(false);
        int mergeCount = mergeOutput.Split('\n', StringSplitOptions.RemoveEmptyEntries).Length;
        string branch = (await RunGitForTextAsync(repoPath, "rev-parse --abbrev-ref HEAD", cancellationToken).ConfigureAwait(false)).Trim();

        string patchPath = Path.Combine(destinationDir, PatchFileName);
        await GitCli.RunToFileAsync(
            repoPath,
            $"format-patch --binary --full-index --no-signature --no-stat --no-merges --stdout {rangeArguments}",
            patchPath,
            cancellationToken).ConfigureAwait(false);

        var manifest = new CommitExportManifest
        {
            CreatedUtc = DateTimeOffset.UtcNow,
            SourceRepository = repoPath,
            SourceBranch = branch,
            BaseCommit = start,
            TipCommit = tipHash,
            IsRootSeries = isRoot,
            MergeCommitCount = mergeCount,
            Commits = commits.Select(commit => new CommitExportEntry
            {
                Hash = commit.FullHash,
                ShortHash = commit.Hash,
                Subject = commit.Message,
                AuthorName = commit.AuthorName,
                AuthorEmail = commit.AuthorEmail,
                AuthorDate = commit.AuthorDate
            }).ToList()
        };

        string manifestJson = JsonSerializer.Serialize(manifest, new JsonSerializerOptions { WriteIndented = true });
        await File.WriteAllTextAsync(
            Path.Combine(destinationDir, ManifestFileName),
            manifestJson,
            new UTF8Encoding(encoderShouldEmitUTF8Identifier: false),
            cancellationToken).ConfigureAwait(false);

        return manifest;
    }

    private static async Task<(string Start, string Tip, bool IsRoot)> ResolveRangeAsync(
        string repoPath,
        string startCommit,
        string tip,
        CancellationToken cancellationToken)
    {
        string start = (await RunGitForTextAsync(repoPath, $"rev-parse --verify \"{startCommit}^{{commit}}\"", cancellationToken).ConfigureAwait(false)).Trim();
        string tipHash = (await RunGitForTextAsync(repoPath, $"rev-parse --verify \"{tip}^{{commit}}\"", cancellationToken).ConfigureAwait(false)).Trim();
        string parents = (await RunGitForTextAsync(repoPath, $"rev-list --parents -n 1 {start}", cancellationToken).ConfigureAwait(false)).Trim();
        bool isRoot = parents.Split(' ', StringSplitOptions.RemoveEmptyEntries).Length == 1;
        return (start, tipHash, isRoot);
    }

    private static async Task EnsureAncestorAsync(string repoPath, string start, string tip, CancellationToken cancellationToken)
    {
        var result = await GitCli.RunAsync(repoPath, $"merge-base --is-ancestor {start} {tip}", cancellationToken).ConfigureAwait(false);
        if (result.ExitCode != 0)
            throw new InvalidOperationException($"'{start}' is not the oldest commit of the range ending at '{tip}'.");
    }

    /// <summary>
    /// Asynchronously exports changed files in (commitId^..toCommit) in parallel.
    /// Returns the number of copied files.
    /// </summary>
    public static async Task<int> ExportChangedFilesAsync(
        string repoPath,
        string commitId,
        string destinationDir,
        string toCommit = "HEAD",
        int maxDegreeOfParallelism = -1,
        CancellationToken cancellationToken = default)
    {
        await EnsureGitRepositoryAsync(repoPath, cancellationToken).ConfigureAwait(false);
        Directory.CreateDirectory(destinationDir);

        string range = $"{commitId}^..{toCommit}";
        string diffOutput = await RunGitForTextAsync(repoPath, $"-c core.quotepath=false diff-tree --no-commit-id --name-status -r {range}", cancellationToken).ConfigureAwait(false);

        var deletedFiles = new ConcurrentBag<string>();
        var filesToExtract = new ConcurrentBag<string>();

        foreach (string rawLine in diffOutput.Split('\n', StringSplitOptions.RemoveEmptyEntries))
        {
            string line = rawLine.TrimEnd('\r');
            if (string.IsNullOrWhiteSpace(line)) continue;

            string[] parts = line.Split('\t');
            char status = parts[0][0];

            switch (status)
            {
                case 'A':
                case 'M':
                case 'C':
                case 'R':
                    string rawPath = status == 'R' ? parts[2] : parts[1];
                    filesToExtract.Add(rawPath);
                    break;

                case 'D':
                    deletedFiles.Add(parts[1].Replace('/', '\\'));
                    break;
            }
        }

        var parallelOptions = new ParallelOptions
        {
            MaxDegreeOfParallelism = maxDegreeOfParallelism <= 0 ? Environment.ProcessorCount : maxDegreeOfParallelism,
            CancellationToken = cancellationToken
        };

        // Extract files concurrently
        await Parallel.ForEachAsync(filesToExtract, parallelOptions, async (rawPath, ct) =>
        {
            string normalizedPath = rawPath.Replace('/', Path.DirectorySeparatorChar);
            string destFilePath = Path.Combine(destinationDir, normalizedPath);

            string? parentDir = Path.GetDirectoryName(destFilePath);
            if (!string.IsNullOrEmpty(parentDir))
                Directory.CreateDirectory(parentDir);

            await WriteGitObjectToFileAsync(repoPath, $"{toCommit}:{rawPath}", destFilePath, ct).ConfigureAwait(false);
        }).ConfigureAwait(false);

        if (!deletedFiles.IsEmpty)
            await WriteDeleteScriptAsync(destinationDir, range, deletedFiles, cancellationToken).ConfigureAwait(false);

        return filesToExtract.Count;
    }

    /// <summary>
    /// Synchronous wrapper for ExportChangedFilesAsync.
    /// </summary>
    public static int ExportChangedFiles(string repoPath, string commitId, string destinationDir, string toCommit = "HEAD")
    {
        return ExportChangedFilesAsync(repoPath, commitId, destinationDir, toCommit).GetAwaiter().GetResult();
    }

    /// <summary>Throws when <paramref name="repoPath"/> is not a valid git working tree.</summary>
    public static async Task EnsureGitRepositoryAsync(string repoPath, CancellationToken cancellationToken = default)
    {
        if (!Directory.Exists(repoPath))
            throw new DirectoryNotFoundException($"Directory not found: {repoPath}");

        var result = await GitCli.RunAsync(repoPath, "rev-parse --is-inside-work-tree", cancellationToken).ConfigureAwait(false);
        if (result.ExitCode != 0)
            throw new InvalidOperationException("The specified directory is not a Git repository.");
    }

    public static void EnsureGitRepository(string repoPath)
    {
        EnsureGitRepositoryAsync(repoPath).GetAwaiter().GetResult();
    }

    private static async Task WriteDeleteScriptAsync(string destinationDir, string range, IEnumerable<string> deletedFiles, CancellationToken cancellationToken)
    {
        var sb = new StringBuilder();
        sb.AppendLine($"# Auto-generated script to delete files changed/removed in range {range}");
        foreach (string delFile in deletedFiles)
            sb.AppendLine($"Remove-Item -Path (Join-Path -Path $PSScriptRoot -ChildPath \"{delFile}\") -Force -ErrorAction SilentlyContinue");

        await File.WriteAllTextAsync(Path.Combine(destinationDir, "delete_files.ps1"), sb.ToString(), Encoding.UTF8, cancellationToken).ConfigureAwait(false);
    }

    private static async Task<string> RunGitForTextAsync(string workingDir, string arguments, CancellationToken cancellationToken = default)
    {
        var result = await GitCli.RunAsync(workingDir, arguments, cancellationToken).ConfigureAwait(false);
        if (result.ExitCode != 0)
            throw new InvalidOperationException($"git {arguments} failed (exit {result.ExitCode}): {result.StdErr.Trim()}");
        return result.StdOut;
    }

    private static Task WriteGitObjectToFileAsync(string workingDir, string gitObject, string destFilePath, CancellationToken cancellationToken = default) =>
        GitCli.RunToFileAsync(workingDir, $"show \"{gitObject}\"", destFilePath, cancellationToken);
}
using GitPngTool.Models;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;

namespace GitPngTool.Services;

/// <summary>
/// Git plumbing used by the encoder: commit range enumeration, per commit diffs and blob extraction.
/// </summary>
public static class GitService
{
    private const char FieldSeparator = '\0';
    private const char RecordSeparator = '\x1e';

    /// <summary>
    /// Reads the latest commits of a repository including hash, commit date, and message.
    /// </summary>
    public static async Task<List<CommitItem>> GetLatestCommitsAsync(string repoPath, int count = 100, CancellationToken cancellationToken = default)
    {
        await EnsureGitRepositoryAsync(repoPath, cancellationToken).ConfigureAwait(false);

        // Format: full hash, ISO commit date, subject (tab-separated)
        string output = await RunGitForTextAsync(repoPath, $"log -{count} --format=\"%H%x09%cI%x09%s\"", cancellationToken).ConfigureAwait(false);
        var commits = new List<CommitItem>();

        foreach (string rawLine in output.Split('\n', StringSplitOptions.RemoveEmptyEntries))
        {
            string line = rawLine.Trim();
            if (line.Length == 0) continue;

            string[] parts = line.Split('\t', 3);

            commits.Add(new CommitItem
            {
                Hash = parts[0],
                Date = parts.Length > 1 && DateTimeOffset.TryParse(parts[1], CultureInfo.InvariantCulture, DateTimeStyles.None, out var date) ? date : null,
                Message = parts.Length > 2 ? parts[2] : string.Empty
            });
        }

        return commits;
    }

    /// <summary>Synchronous wrapper for GetLatestCommitsAsync.</summary>
    public static List<CommitItem> GetLatestCommits(string repoPath, int count = 100) =>
        GetLatestCommitsAsync(repoPath, count).GetAwaiter().GetResult();

    /// <summary>Returns the first parent of <paramref name="commitHash"/>, or null for a root commit.</summary>
    public static async Task<string?> GetFirstParentAsync(string repoPath, string commitHash, CancellationToken cancellationToken = default)
    {
        var result = await RunGitAsync(repoPath, $"rev-list --parents -n 1 {commitHash}", cancellationToken).ConfigureAwait(false);
        if (result.ExitCode != 0)
            throw new InvalidOperationException($"git rev-list failed for '{commitHash}': {result.StdErr}");

        string[] parts = result.StdOut.Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries);
        return parts.Length > 1 ? parts[1] : null;
    }

    /// <summary>
    /// Enumerates the commits in <paramref name="baseExclusive"/>..<paramref name="endCommit"/>,
    /// oldest first, following first parents only so the result can be replayed linearly.
    /// When <paramref name="baseExclusive"/> is null the whole history of <paramref name="endCommit"/> is returned.
    /// </summary>
    public static async Task<List<GitCommitInfo>> GetCommitRangeAsync(
        string repoPath,
        string? baseExclusive,
        string endCommit,
        CancellationToken cancellationToken = default)
    {
        await EnsureGitRepositoryAsync(repoPath, cancellationToken).ConfigureAwait(false);

        string range = string.IsNullOrWhiteSpace(baseExclusive) ? endCommit : $"{baseExclusive}..{endCommit}";
        string format = $"--format=%H%x00%T%x00%P%x00%an%x00%ae%x00%aI%x00%s%x00%b%x1e";
        string output = await RunGitForTextAsync(repoPath, $"log --first-parent --reverse {format} {range} --", cancellationToken).ConfigureAwait(false);

        var commits = new List<GitCommitInfo>();
        foreach (string rawRecord in output.Split(RecordSeparator))
        {
            string record = rawRecord.Trim('\r', '\n');
            if (record.Length == 0) continue;

            string[] fields = record.Split(FieldSeparator);
            if (fields.Length < 7)
                continue;

            string parents = fields[2].Trim();
            string? firstParent = parents.Length == 0 ? null : parents.Split(' ')[0];

            commits.Add(new GitCommitInfo
            {
                Hash = fields[0],
                TreeHash = fields[1],
                FirstParentHash = firstParent,
                AuthorName = fields[3],
                AuthorEmail = fields[4],
                AuthorDate = DateTimeOffset.TryParse(fields[5], CultureInfo.InvariantCulture, DateTimeStyles.None, out var date) ? date : null,
                Subject = fields[6],
                Body = fields.Length > 7 ? fields[7].TrimEnd('\r', '\n') : string.Empty
            });
        }

        return commits;
    }

    /// <summary>
    /// Exports every commit of a range as a separate manifest entry.
    /// Blob contents are written to <paramref name="stagingDirectory"/> as "&lt;FileId&gt;.bin"
    /// and a manifest.json describing the whole range is created next to them.
    /// </summary>
    public static async Task<GitPngExportResult> ExportCommitRangeAsync(
        string repoPath,
        string? baseExclusive,
        string endCommit,
        string stagingDirectory,
        string? sourceRepositoryName = null,
        CancellationToken cancellationToken = default)
    {
        List<GitCommitInfo> commits = await GetCommitRangeAsync(repoPath, baseExclusive, endCommit, cancellationToken).ConfigureAwait(false);
        if (commits.Count == 0)
            throw new InvalidOperationException("No commits were found in the selected range.");

        Directory.CreateDirectory(stagingDirectory);

        var warnings = new List<string>();
        var manifest = new GitPngManifest
        {
            BaseCommit = baseExclusive,
            EndCommit = endCommit,
            SourceRepository = sourceRepositoryName
        };

        var fileIdByBlobSha = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        int nextFileId = 1;

        using var blobs = new GitBlobReader(repoPath);

        for (int index = 0; index < commits.Count; index++)
        {
            GitCommitInfo commit = commits[index];
            List<CommitChange> changes = await GetCommitChangesAsync(repoPath, commit, warnings, cancellationToken).ConfigureAwait(false);

            var manifestCommit = new ManifestCommit
            {
                Index = index,
                CommitHash = commit.Hash,
                ParentCommitHash = commit.FirstParentHash,
                TreeHash = commit.TreeHash,
                CommitMessage = commit.Subject,
                CommitBody = commit.Body,
                AuthorName = commit.AuthorName,
                AuthorEmail = commit.AuthorEmail,
                AuthorDate = commit.AuthorDate
            };

            foreach (CommitChange change in changes.OrderBy(c => c.Path, StringComparer.Ordinal))
            {
                switch (change.Kind)
                {
                    case ChangeKind.Deleted:
                        manifestCommit.DeletedFiles.Add(new ManifestDeletedFile { FilePath = change.Path });
                        break;

                    case ChangeKind.Added:
                        manifestCommit.AddedFiles.Add(new ManifestAddedFile
                        {
                            FilePath = change.Path,
                            FileId = ResolveFileId(change.BlobSha!),
                            OldFilePath = change.OldPath,
                            Mode = change.Mode
                        });
                        break;

                    case ChangeKind.Updated:
                        manifestCommit.UpdatedFiles.Add(new ManifestUpdatedFile
                        {
                            FilePath = change.Path,
                            FileId = ResolveFileId(change.BlobSha!),
                            Mode = change.Mode
                        });
                        break;
                }
            }

            manifest.Commits.Add(manifestCommit);
        }

        ManifestService.WriteManifest(stagingDirectory, manifest);

        return new GitPngExportResult
        {
            Manifest = manifest,
            Warnings = warnings
        };

        int ResolveFileId(string blobSha)
        {
            if (fileIdByBlobSha.TryGetValue(blobSha, out int existingId))
                return existingId;

            int fileId = nextFileId++;
            string destination = Path.Combine(stagingDirectory, ManifestService.GetBlobFileName(fileId));
            long length = blobs.WriteBlobToFile(blobSha, destination, out string sha256);
            manifest.Files[fileId.ToString(CultureInfo.InvariantCulture)] = new ManifestFileInfo
            {
                Length = length,
                Sha256 = sha256
            };
            fileIdByBlobSha[blobSha] = fileId;
            return fileId;
        }
    }

    /// <summary>Synchronous wrapper for ExportCommitRangeAsync.</summary>
    public static GitPngExportResult ExportCommitRange(
        string repoPath,
        string? baseExclusive,
        string endCommit,
        string stagingDirectory,
        string? sourceRepositoryName = null) =>
        ExportCommitRangeAsync(repoPath, baseExclusive, endCommit, stagingDirectory, sourceRepositoryName).GetAwaiter().GetResult();

    /// <summary>Throws when <paramref name="repoPath"/> is not a valid git working tree.</summary>
    public static async Task EnsureGitRepositoryAsync(string repoPath, CancellationToken cancellationToken = default)
    {
        if (!Directory.Exists(repoPath))
            throw new DirectoryNotFoundException($"Directory not found: {repoPath}");

        var result = await RunGitAsync(repoPath, "rev-parse --is-inside-work-tree", cancellationToken).ConfigureAwait(false);
        if (result.ExitCode != 0)
            throw new InvalidOperationException("The specified directory is not a Git repository.");
    }

    public static void EnsureGitRepository(string repoPath) =>
        EnsureGitRepositoryAsync(repoPath).GetAwaiter().GetResult();

    private static async Task<List<CommitChange>> GetCommitChangesAsync(
        string repoPath,
        GitCommitInfo commit,
        List<string> warnings,
        CancellationToken cancellationToken)
    {
        string shortHash = commit.Hash.Length <= 8 ? commit.Hash : commit.Hash[..8];

        // Root commits are diffed against an empty tree via --root; merges against their first parent.
        string arguments = commit.FirstParentHash is null
            ? $"diff-tree -r -M --raw -z --no-commit-id --root {commit.Hash}"
            : $"diff-tree -r -M --raw -z --no-commit-id {commit.FirstParentHash} {commit.Hash}";

        string diff = await RunGitForTextAsync(repoPath, arguments, cancellationToken).ConfigureAwait(false);
        var changes = new List<CommitChange>();

        string[] tokens = diff.Split('\0');
        for (int i = 0; i < tokens.Length; i++)
        {
            string token = tokens[i];
            if (token.Length == 0 || token[0] != ':')
                continue;

            // :<oldmode> <newmode> <oldsha> <newsha> <status>
            string[] meta = token.Split(' ');
            if (meta.Length < 5)
                continue;

            string oldMode = meta[0].TrimStart(':');
            string newMode = meta[1];
            string newSha = meta[3];
            string status = meta[4];
            char code = status[0];

            if (i + 1 >= tokens.Length)
                break;

            string path1 = tokens[++i];
            string path2 = path1;
            if (code is 'R' or 'C')
            {
                if (i + 1 >= tokens.Length)
                    break;
                path2 = tokens[++i];
            }

            if (oldMode == "160000" || newMode == "160000")
            {
                warnings.Add($"{shortHash}: submodule '{path2}' skipped (submodules are not supported).");
                continue;
            }

            if (newMode == "120000")
                warnings.Add($"{shortHash}: symlink '{path2}' stored as a regular file.");

            switch (code)
            {
                case 'A':
                    changes.Add(new CommitChange(ChangeKind.Added, path2, null, newSha, newMode));
                    break;

                case 'C':
                    changes.Add(new CommitChange(ChangeKind.Added, path2, path1, newSha, newMode));
                    break;

                case 'M':
                case 'T':
                    changes.Add(new CommitChange(ChangeKind.Updated, path2, null, newSha, newMode));
                    break;

                case 'D':
                    changes.Add(new CommitChange(ChangeKind.Deleted, path1, null, null, oldMode));
                    break;

                case 'R':
                    // Rename is replayed as a delete of the old path followed by an add of the new one.
                    changes.Add(new CommitChange(ChangeKind.Deleted, path1, null, null, oldMode));
                    changes.Add(new CommitChange(ChangeKind.Added, path2, path1, newSha, newMode));
                    break;

                default:
                    warnings.Add($"{shortHash}: unhandled git status '{status}' for '{path2}'.");
                    break;
            }
        }

        return changes;
    }

    private static async Task<string> RunGitForTextAsync(string workingDir, string arguments, CancellationToken cancellationToken = default)
    {
        var result = await RunGitAsync(workingDir, arguments, cancellationToken).ConfigureAwait(false);
        if (result.ExitCode != 0)
            throw new InvalidOperationException($"git {arguments} failed (exit {result.ExitCode}): {result.StdErr}");
        return result.StdOut;
    }

    internal static async Task<(int ExitCode, string StdOut, string StdErr)> RunGitAsync(string workingDir, string arguments, CancellationToken cancellationToken = default)
    {
        var psi = CreateGitProcess(workingDir, arguments);
        using var process = Process.Start(psi)!;

        var stdOutTask = process.StandardOutput.ReadToEndAsync(cancellationToken);
        var stdErrTask = process.StandardError.ReadToEndAsync(cancellationToken);

        await process.WaitForExitAsync(cancellationToken).ConfigureAwait(false);

        return (process.ExitCode, await stdOutTask.ConfigureAwait(false), await stdErrTask.ConfigureAwait(false));
    }

    private static ProcessStartInfo CreateGitProcess(string workingDir, string arguments) => new()
    {
        FileName = "git",
        Arguments = arguments,
        WorkingDirectory = workingDir,
        RedirectStandardOutput = true,
        RedirectStandardError = true,
        UseShellExecute = false,
        CreateNoWindow = true,
        StandardOutputEncoding = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false)
    };

    private enum ChangeKind
    {
        Added,
        Updated,
        Deleted
    }

    private sealed record CommitChange(ChangeKind Kind, string Path, string? OldPath, string? BlobSha, string Mode);
}

/// <summary>Commit metadata read from <c>git log</c>.</summary>
public sealed class GitCommitInfo
{
    public string Hash { get; init; } = string.Empty;
    public string TreeHash { get; init; } = string.Empty;
    public string? FirstParentHash { get; init; }
    public string AuthorName { get; init; } = string.Empty;
    public string AuthorEmail { get; init; } = string.Empty;
    public DateTimeOffset? AuthorDate { get; init; }
    public string Subject { get; init; } = string.Empty;
    public string Body { get; init; } = string.Empty;
}

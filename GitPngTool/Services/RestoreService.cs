using GitPngTool.Models;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Security.Cryptography;
using System.Text;

namespace GitPngTool.Services;

/// <summary>
/// Replays a manifest commit by commit into a target directory, either as plain working tree
/// files or as real git commits.
/// </summary>
public static class RestoreService
{
    public static RestoreReport Restore(string stagingDirectory, RestoreOptions options, Action<string>? log = null)
    {
        GitPngManifest manifest = ManifestService.ReadManifest(stagingDirectory);
        return Restore(manifest, stagingDirectory, options, log);
    }

    public static RestoreReport Restore(GitPngManifest manifest, string stagingDirectory, RestoreOptions options, Action<string>? log = null)
    {
        IReadOnlyList<string> errors = ManifestService.Validate(manifest);
        if (errors.Count > 0)
            throw new InvalidDataException(
                "Manifest validation failed:" + Environment.NewLine + string.Join(Environment.NewLine, errors));

        if (string.IsNullOrWhiteSpace(options.TargetDirectory))
            throw new ArgumentException("A target directory is required.", nameof(options));

        List<ManifestCommit> commits = manifest.Commits.OrderBy(c => c.Index).ToList();
        (int from, int to) = ResolveCommitRange(options.FromIndex, options.ToIndex, commits.Count);

        var report = new RestoreReport { DryRun = options.DryRun };

        if (options.VerifyHashes)
            VerifyReferencedBlobs(manifest, stagingDirectory, commits, from, to);

        Directory.CreateDirectory(options.TargetDirectory);

        if (options.DryRun)
        {
            for (int i = from; i <= to; i++)
            {
                report.FilesDeleted += options.ApplyDeletions ? commits[i].DeletedFiles.Count : 0;
                report.FilesWritten += commits[i].AddedFiles.Count + commits[i].UpdatedFiles.Count;
                report.CommitsApplied++;
            }

            log?.Invoke($"Dry run: {report.CommitsApplied} commit(s), {report.FilesWritten} file write(s), {report.FilesDeleted} deletion(s) would be applied.");
            return report;
        }

        if (options.Mode == RestoreMode.GitCommits)
            EnsureGitRepository(options.TargetDirectory, log);

        for (int i = from; i <= to; i++)
        {
            ManifestCommit commit = commits[i];
            log?.Invoke($"[{i + 1}/{to + 1}] {commit.CommitMessage}");

            ApplyFiles(commit, stagingDirectory, options, report);

            if (options.Mode == RestoreMode.GitCommits)
                CreateGitCommit(commit, options, report, log);

            report.CommitsApplied++;
        }

        return report;
    }

    /// <summary>
    /// Validates a requested replay range against the number of commits stored in the archive and
    /// clamps the end index to the last archived commit. The exception message is user facing and
    /// states the valid range so the UI can show it directly.
    /// </summary>
    public static (int From, int To) ResolveCommitRange(int fromIndex, int? toIndex, int commitCount)
    {
        if (commitCount <= 0)
            throw new ArgumentException("The archive does not contain any commits to restore.");

        int lastIndex = commitCount - 1;
        string validRange = $"the archive contains {commitCount} commit(s), so valid indexes are 0..{lastIndex}";

        if (fromIndex >= commitCount)
            throw new ArgumentException($"'From' commit index {fromIndex} is outside the archive: {validRange}.");

        if (toIndex < 0)
            throw new ArgumentException($"'To' commit index {toIndex} cannot be negative: {validRange}.");

        int from = Math.Max(0, fromIndex);
        int to = Math.Min(toIndex ?? lastIndex, lastIndex);

        if (from > to)
            throw new ArgumentException($"'From' commit index {from} must not be greater than 'To' commit index {to}: {validRange}.");

        return (from, to);
    }

    private static void ApplyFiles(ManifestCommit commit, string stagingDirectory, RestoreOptions options, RestoreReport report)
    {
        if (options.ApplyDeletions)
        {
            foreach (ManifestDeletedFile deleted in commit.DeletedFiles)
            {
                string path = ManifestService.ResolveTargetPath(options.TargetDirectory, deleted.FilePath);
                if (File.Exists(path))
                {
                    File.Delete(path);
                    report.FilesDeleted++;
                }
            }
        }

        var writes = commit.AddedFiles
            .Select(f => (f.FilePath, f.FileId))
            .Concat(commit.UpdatedFiles.Select(f => (f.FilePath, f.FileId)));

        foreach ((string filePath, int fileId) in writes)
        {
            string destination = ManifestService.ResolveTargetPath(options.TargetDirectory, filePath);

            if (File.Exists(destination))
            {
                OverwritePolicy policy = options.Mode == RestoreMode.GitCommits ? OverwritePolicy.Overwrite : options.Overwrite;
                switch (policy)
                {
                    case OverwritePolicy.Skip:
                        report.FilesSkipped++;
                        continue;
                    case OverwritePolicy.Fail:
                        throw new IOException($"File already exists and the overwrite policy is 'Fail': {destination}");
                }
            }

            string? parent = Path.GetDirectoryName(destination);
            if (!string.IsNullOrEmpty(parent))
                Directory.CreateDirectory(parent);

            string source = Path.Combine(stagingDirectory, ManifestService.GetBlobFileName(fileId));
            File.Copy(source, destination, overwrite: true);
            report.FilesWritten++;
        }
    }

    private static void CreateGitCommit(ManifestCommit commit, RestoreOptions options, RestoreReport report, Action<string>? log)
    {
        string target = options.TargetDirectory;

        RunGit(target, new[] { "add", "-A" }, environment: null);

        foreach (string executable in commit.AddedFiles.Where(f => f.Mode == "100755").Select(f => f.FilePath)
                     .Concat(commit.UpdatedFiles.Where(f => f.Mode == "100755").Select(f => f.FilePath)))
        {
            RunGit(target, new[] { "update-index", "--chmod=+x", "--", executable }, environment: null);
        }

        string message = string.IsNullOrWhiteSpace(commit.CommitBody)
            ? commit.CommitMessage
            : commit.CommitMessage + "\n\n" + commit.CommitBody;

        string authorName = string.IsNullOrWhiteSpace(commit.AuthorName) ? "GitPngTool" : commit.AuthorName;
        string authorEmail = string.IsNullOrWhiteSpace(commit.AuthorEmail) ? "gitpngtool@localhost" : commit.AuthorEmail;
        string date = (commit.AuthorDate ?? DateTimeOffset.UtcNow).ToString("o", CultureInfo.InvariantCulture);

        var environment = new Dictionary<string, string>
        {
            ["GIT_AUTHOR_NAME"] = authorName,
            ["GIT_AUTHOR_EMAIL"] = authorEmail,
            ["GIT_AUTHOR_DATE"] = date,
            ["GIT_COMMITTER_NAME"] = authorName,
            ["GIT_COMMITTER_EMAIL"] = authorEmail,
            ["GIT_COMMITTER_DATE"] = date
        };

        RunGit(target, new[] { "commit", "--allow-empty", "--no-verify", "-m", message }, environment);

        string tree = RunGitCapture(target, new[] { "rev-parse", "HEAD^{tree}" }).Trim();
        if (!string.Equals(tree, commit.TreeHash, StringComparison.OrdinalIgnoreCase))
        {
            string warning = $"commit #{commit.Index} ({commit.CommitMessage}): expected tree {commit.TreeHash}, got {tree}.";
            report.TreeMismatches.Add(warning);
            log?.Invoke("WARNING: " + warning);
        }
    }

    private static void VerifyReferencedBlobs(
        GitPngManifest manifest,
        string stagingDirectory,
        List<ManifestCommit> commits,
        int from,
        int to)
    {
        var fileIds = new HashSet<int>();
        for (int i = from; i <= to; i++)
        {
            foreach (ManifestAddedFile added in commits[i].AddedFiles) fileIds.Add(added.FileId);
            foreach (ManifestUpdatedFile updated in commits[i].UpdatedFiles) fileIds.Add(updated.FileId);
        }

        foreach (int fileId in fileIds)
        {
            string key = fileId.ToString(CultureInfo.InvariantCulture);
            if (!manifest.Files.TryGetValue(key, out ManifestFileInfo? info))
                throw new InvalidDataException($"FileId {fileId} is missing from the Files table.");

            string blobPath = Path.Combine(stagingDirectory, ManifestService.GetBlobFileName(fileId));
            if (!File.Exists(blobPath))
                throw new FileNotFoundException($"Archive file '{ManifestService.GetBlobFileName(fileId)}' is missing.", blobPath);

            var fileInfo = new FileInfo(blobPath);
            if (fileInfo.Length != info.Length)
                throw new InvalidDataException($"Archive file '{fileInfo.Name}' has {fileInfo.Length} bytes but the manifest records {info.Length}.");

            string actualHash;
            using (var stream = File.OpenRead(blobPath))
            {
                actualHash = Convert.ToHexString(SHA256.HashData(stream)).ToLowerInvariant();
            }

            if (!string.Equals(actualHash, info.Sha256, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException($"Archive file '{fileInfo.Name}' failed SHA-256 verification.");
        }
    }

    private static void EnsureGitRepository(string targetDirectory, Action<string>? log)
    {
        var probe = RunGitCore(targetDirectory, new[] { "rev-parse", "--is-inside-work-tree" }, environment: null);
        if (probe.ExitCode == 0)
            return;

        log?.Invoke("Target is not a git repository. Running 'git init'...");
        RunGit(targetDirectory, new[] { "init" }, environment: null);
    }

    private static void RunGit(string workingDirectory, IReadOnlyList<string> arguments, IReadOnlyDictionary<string, string>? environment)
    {
        var result = RunGitCore(workingDirectory, arguments, environment);
        if (result.ExitCode != 0)
            throw new InvalidOperationException($"git {string.Join(' ', arguments)} failed (exit {result.ExitCode}): {result.StdErr.Trim()}");
    }

    private static string RunGitCapture(string workingDirectory, IReadOnlyList<string> arguments)
    {
        var result = RunGitCore(workingDirectory, arguments, environment: null);
        if (result.ExitCode != 0)
            throw new InvalidOperationException($"git {string.Join(' ', arguments)} failed (exit {result.ExitCode}): {result.StdErr.Trim()}");
        return result.StdOut;
    }

    private static (int ExitCode, string StdOut, string StdErr) RunGitCore(
        string workingDirectory,
        IReadOnlyList<string> arguments,
        IReadOnlyDictionary<string, string>? environment)
    {
        var psi = new ProcessStartInfo
        {
            FileName = "git",
            WorkingDirectory = workingDirectory,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
            StandardOutputEncoding = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false)
        };

        // Keep byte-for-byte fidelity of the archived blobs regardless of the machine's git config.
        psi.ArgumentList.Add("-c");
        psi.ArgumentList.Add("core.autocrlf=false");
        psi.ArgumentList.Add("-c");
        psi.ArgumentList.Add("core.safecrlf=false");
        psi.ArgumentList.Add("-c");
        psi.ArgumentList.Add("commit.gpgsign=false");

        foreach (string argument in arguments)
            psi.ArgumentList.Add(argument);

        if (environment is not null)
        {
            foreach (KeyValuePair<string, string> pair in environment)
                psi.Environment[pair.Key] = pair.Value;
        }

        using var process = Process.Start(psi) ?? throw new InvalidOperationException("Failed to start git.");
        string stdOut = process.StandardOutput.ReadToEnd();
        string stdErr = process.StandardError.ReadToEnd();
        process.WaitForExit();

        return (process.ExitCode, stdOut, stdErr);
    }
}

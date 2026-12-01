using System.IO;
using System.Text;

namespace GitPngTool.Services;

/// <summary>Options controlling how a patch series is replayed into a repository.</summary>
public sealed class ReplayOptions
{
    /// <summary>When set, a new branch with this name is created and checked out before applying.</summary>
    public string? NewBranchName { get; init; }

    /// <summary>Keep the original author date as the committer date so replayed history keeps its dates.</summary>
    public bool PreserveAuthorDateAsCommitDate { get; init; } = true;

    /// <summary>Fall back to a three-way merge when a patch does not apply cleanly.</summary>
    public bool UseThreeWayMerge { get; init; }

    /// <summary>Apply even when the target repository has uncommitted changes.</summary>
    public bool AllowDirtyWorkingTree { get; init; }
}

/// <summary>Outcome of replaying a patch series.</summary>
public sealed class ReplayResult
{
    public bool Success { get; init; }
    public int AppliedCommitCount { get; init; }
    public string? ErrorMessage { get; init; }
    public IReadOnlyList<string> AppliedSubjects { get; init; } = Array.Empty<string>();
}

/// <summary>
/// Replays a <c>git format-patch</c> mbox series into a (usually separate) repository using
/// <c>git am</c>, preserving commit order, messages, authors, binary changes, renames and deletions.
/// </summary>
public static class GitReplayService
{
    public static async Task<ReplayResult> ApplySeriesAsync(
        string repoPath,
        string mboxPath,
        ReplayOptions? options = null,
        Action<string>? log = null,
        CancellationToken cancellationToken = default)
    {
        options ??= new ReplayOptions();

        if (!Directory.Exists(repoPath))
            throw new DirectoryNotFoundException($"Target repository not found: {repoPath}");
        if (!File.Exists(mboxPath))
            throw new FileNotFoundException("Patch series file not found.", mboxPath);

        var repoCheck = await GitCli.RunAsync(repoPath, "rev-parse --is-inside-work-tree", cancellationToken).ConfigureAwait(false);
        if (repoCheck.ExitCode != 0)
            throw new InvalidOperationException($"'{repoPath}' is not a Git repository.");

        if (!options.AllowDirtyWorkingTree)
        {
            var status = await GitCli.RunAsync(repoPath, "status --porcelain", cancellationToken).ConfigureAwait(false);
            status.EnsureSuccess("status --porcelain");
            if (!string.IsNullOrWhiteSpace(status.StdOut))
                throw new InvalidOperationException(
                    "The target repository has uncommitted changes. Commit or stash them before applying the commit series.");
        }

        int commitsBefore = await CountCommitsAsync(repoPath, cancellationToken).ConfigureAwait(false);

        if (!string.IsNullOrWhiteSpace(options.NewBranchName))
        {
            string branch = options.NewBranchName.Trim();
            var switchResult = await GitCli.RunAsync(repoPath, $"switch -c {GitCli.Quote(branch)}", cancellationToken).ConfigureAwait(false);
            if (switchResult.ExitCode != 0)
                throw new InvalidOperationException($"Failed to create branch '{branch}': {switchResult.StdErr.Trim()}");

            log?.Invoke($"Created and switched to branch '{branch}'.");
        }

        // --keep-cr is required because patch content may legitimately contain CRLF line endings.
        // --empty=keep preserves intentionally empty commits. --whitespace=nowarn silences CRLF noise.
        var arguments = new StringBuilder("am --keep-cr --empty=keep --whitespace=nowarn");
        if (options.PreserveAuthorDateAsCommitDate)
            arguments.Append(" --committer-date-is-author-date");
        if (options.UseThreeWayMerge)
            arguments.Append(" --3way");
        arguments.Append(' ').Append(GitCli.Quote(mboxPath));

        log?.Invoke($"Applying commit series: git {arguments}");
        var amResult = await GitCli.RunAsync(repoPath, arguments.ToString(), cancellationToken).ConfigureAwait(false);

        foreach (string line in amResult.StdOut.Split('\n', StringSplitOptions.RemoveEmptyEntries))
            log?.Invoke(line.TrimEnd('\r'));

        if (amResult.ExitCode != 0)
        {
            string stdErr = amResult.StdErr.Trim();
            if (stdErr.Length > 0)
                log?.Invoke(stdErr);

            log?.Invoke("Resolve the conflicts and run 'git am --continue', or run 'git am --abort' to roll back.");

            return new ReplayResult
            {
                Success = false,
                ErrorMessage = stdErr.Length > 0 ? stdErr : "git am failed."
            };
        }

        int commitsAfter = await CountCommitsAsync(repoPath, cancellationToken).ConfigureAwait(false);
        int applied = Math.Max(0, commitsAfter - commitsBefore);
        var subjects = await GetLastSubjectsAsync(repoPath, applied, cancellationToken).ConfigureAwait(false);

        log?.Invoke($"Applied {applied} commit(s) successfully.");
        return new ReplayResult
        {
            Success = true,
            AppliedCommitCount = applied,
            AppliedSubjects = subjects
        };
    }

    private static async Task<int> CountCommitsAsync(string repoPath, CancellationToken cancellationToken)
    {
        var result = await GitCli.RunAsync(repoPath, "rev-list --count HEAD", cancellationToken).ConfigureAwait(false);
        return result.ExitCode == 0 && int.TryParse(result.StdOut.Trim(), out int count) ? count : 0;
    }

    private static async Task<IReadOnlyList<string>> GetLastSubjectsAsync(string repoPath, int count, CancellationToken cancellationToken)
    {
        if (count <= 0)
            return Array.Empty<string>();

        // --reverse cannot be combined with -n here (the limit is applied before the reversal),
        // so take the newest commits and reverse them in memory to report them in apply order.
        var result = await GitCli.RunAsync(repoPath, $"log --format=%s -n {count}", cancellationToken).ConfigureAwait(false);
        if (result.ExitCode != 0)
            return Array.Empty<string>();

        var subjects = result.StdOut
            .Split('\n', StringSplitOptions.RemoveEmptyEntries)
            .Select(line => line.TrimEnd('\r'))
            .ToList();

        subjects.Reverse();
        return subjects;
    }
}

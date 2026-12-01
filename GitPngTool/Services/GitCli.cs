using System.Diagnostics;
using System.IO;
using System.Text;

namespace GitPngTool.Services;

/// <summary>Result of a git command invocation.</summary>
internal readonly record struct GitResult(int ExitCode, string StdOut, string StdErr)
{
    /// <summary>Throws when the command failed, including the captured standard error.</summary>
    public void EnsureSuccess(string arguments)
    {
        if (ExitCode != 0)
            throw new InvalidOperationException($"git {arguments} failed (exit {ExitCode}): {StdErr.Trim()}");
    }
}

/// <summary>
/// Low-level git process helper shared by the git services. Arguments are passed verbatim
/// (no shell), so characters such as <c>^</c> and quoted paths reach git untouched.
/// </summary>
internal static class GitCli
{
    internal static string Quote(string value)
    {
        // Windows command-line rules: a backslash directly before the closing quote escapes it,
        // so a trailing backslash has to be doubled. Quotes are invalid in paths and branch names.
        string cleaned = value.Replace("\"", string.Empty);
        if (cleaned.EndsWith('\\'))
            cleaned += "\\";

        return "\"" + cleaned + "\"";
    }

    internal static ProcessStartInfo Create(string workingDir, string arguments) => new()
    {
        FileName = "git",
        Arguments = arguments,
        WorkingDirectory = workingDir,
        RedirectStandardOutput = true,
        RedirectStandardError = true,
        UseShellExecute = false,
        CreateNoWindow = true,
        StandardOutputEncoding = Encoding.UTF8,
        StandardErrorEncoding = Encoding.UTF8
    };

    internal static async Task<GitResult> RunAsync(string workingDir, string arguments, CancellationToken cancellationToken = default)
    {
        using var process = Process.Start(Create(workingDir, arguments))!;

        var stdOutTask = process.StandardOutput.ReadToEndAsync(cancellationToken);
        var stdErrTask = process.StandardError.ReadToEndAsync(cancellationToken);

        await process.WaitForExitAsync(cancellationToken).ConfigureAwait(false);

        return new GitResult(process.ExitCode, await stdOutTask.ConfigureAwait(false), await stdErrTask.ConfigureAwait(false));
    }

    /// <summary>
    /// Runs git and copies the raw standard output bytes to <paramref name="outputFile"/>.
    /// Used for binary-safe payloads such as <c>git format-patch --stdout</c> and <c>git show</c>.
    /// </summary>
    internal static async Task RunToFileAsync(string workingDir, string arguments, string outputFile, CancellationToken cancellationToken = default)
    {
        using var process = Process.Start(Create(workingDir, arguments))!;

        var stdErrTask = process.StandardError.ReadToEndAsync(cancellationToken);

        await using (var fileStream = new FileStream(outputFile, FileMode.Create, FileAccess.Write, FileShare.None, 81920, useAsync: true))
        {
            await process.StandardOutput.BaseStream.CopyToAsync(fileStream, cancellationToken).ConfigureAwait(false);
        }

        await process.WaitForExitAsync(cancellationToken).ConfigureAwait(false);

        if (process.ExitCode != 0)
        {
            string stdErr = await stdErrTask.ConfigureAwait(false);
            throw new InvalidOperationException($"git {arguments} failed (exit {process.ExitCode}): {stdErr.Trim()}");
        }
    }
}

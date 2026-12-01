using System.Diagnostics;
using System.IO;
using System.Text;

namespace GitPngTool.Tests.Support;

/// <summary>
/// Creates a throwaway git repository whose configuration is fully isolated from the machine's
/// global/system settings, so tests never touch a real repository or the user's git config.
/// </summary>
internal sealed class TempGitRepository : IDisposable
{
    public string Path { get; }

    public TempGitRepository(bool initialize = true, string branch = "main")
    {
        Path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "GitPngTest_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path);

        if (initialize)
            Initialize(branch);
    }

    public void Initialize(string branch = "main")
    {
        RunGit("init", "-b", branch);
        RunGit("config", "user.name", "GitPng Test");
        RunGit("config", "user.email", "gitpng@example.com");
        RunGit("config", "commit.gpgsign", "false");
        RunGit("config", "tag.gpgsign", "false");
        RunGit("config", "core.autocrlf", "false");
        RunGit("config", "core.safecrlf", "false");
        RunGit("config", "core.filemode", "false");
    }

    public string HeadCommit => RunGit("rev-parse", "HEAD").Trim();

    public string StatusPorcelain => RunGit("status", "--porcelain").Trim();

    public string RunGit(params string[] arguments)
    {
        var (exitCode, stdout, stderr) = RunGitRaw(arguments);
        if (exitCode != 0)
            throw new InvalidOperationException($"git {string.Join(' ', arguments)} failed (exit {exitCode}): {stderr}");

        return stdout;
    }

    public (int ExitCode, string StdOut, string StdErr) RunGitRaw(params string[] arguments)
    {
        var startInfo = new ProcessStartInfo("git")
        {
            WorkingDirectory = Path,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
            StandardOutputEncoding = new UTF8Encoding(false),
            StandardErrorEncoding = new UTF8Encoding(false)
        };

        foreach (string argument in arguments)
            startInfo.ArgumentList.Add(argument);

        startInfo.Environment["GIT_TERMINAL_PROMPT"] = "0";
        startInfo.Environment["GIT_CONFIG_NOSYSTEM"] = "1";
        startInfo.Environment["GIT_CONFIG_GLOBAL"] = System.IO.Path.Combine(Path, "no-global-config");

        using var process = Process.Start(startInfo)!;
        string stdout = process.StandardOutput.ReadToEnd();
        string stderr = process.StandardError.ReadToEnd();
        process.WaitForExit();

        return (process.ExitCode, stdout, stderr);
    }

    public void WriteText(string relativePath, string content)
    {
        string fullPath = FullPath(relativePath);
        Directory.CreateDirectory(System.IO.Path.GetDirectoryName(fullPath)!);
        File.WriteAllText(fullPath, content, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
    }

    public void WriteBytes(string relativePath, byte[] content)
    {
        string fullPath = FullPath(relativePath);
        Directory.CreateDirectory(System.IO.Path.GetDirectoryName(fullPath)!);
        File.WriteAllBytes(fullPath, content);
    }

    public string FullPath(string relativePath) =>
        System.IO.Path.Combine(Path, relativePath.Replace('/', System.IO.Path.DirectorySeparatorChar));

    public string Commit(string subject, string? body = null)
    {
        RunGit("add", "-A");

        var arguments = new List<string> { "commit", "-m", subject };
        if (body != null)
        {
            arguments.Add("-m");
            arguments.Add(body);
        }

        RunGit(arguments.ToArray());
        return HeadCommit;
    }

    public string CommitEmpty(string subject)
    {
        RunGit("commit", "--allow-empty", "-m", subject);
        return HeadCommit;
    }

    public string[] Subjects(string range) =>
        SplitLines(RunGit("log", "--reverse", "--format=%s", range));

    public string[] WorkingTreeFiles() => SplitLines(RunGit("ls-files"));

    private static string[] SplitLines(string value) =>
        value.Split('\n', StringSplitOptions.RemoveEmptyEntries)
            .Select(line => line.TrimEnd('\r'))
            .ToArray();

    public void Dispose()
    {
        try
        {
            ClearReadOnlyAttributes(new DirectoryInfo(Path));
            Directory.Delete(Path, recursive: true);
        }
        catch (IOException)
        {
            // Best-effort cleanup of temp data.
        }
        catch (UnauthorizedAccessException)
        {
            // Best-effort cleanup of temp data.
        }
    }

    private static void ClearReadOnlyAttributes(DirectoryInfo directory)
    {
        foreach (FileInfo file in directory.GetFiles("*", SearchOption.AllDirectories))
            file.Attributes = FileAttributes.Normal;

        foreach (DirectoryInfo subDirectory in directory.GetDirectories("*", SearchOption.AllDirectories))
            subDirectory.Attributes = FileAttributes.Normal;
    }
}

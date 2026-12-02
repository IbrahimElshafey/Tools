using GitPngTool.Services;
using System.Diagnostics;
using System.IO;
using System.Text;

namespace GitPngTool.Tests;

/// <summary>A throwaway local git repository used by the transfer tests.</summary>
internal sealed class TestRepository : IDisposable
{
    public string Path { get; }

    public TestRepository(bool initialize = true)
    {
        Path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "GitPngTest_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path);

        if (!initialize)
            return;

        Run("init", "-q", "-b", "main");
        Run("config", "user.name", "Test User");
        Run("config", "user.email", "test@example.com");
        Run("config", "core.autocrlf", "false");
        Run("config", "commit.gpgsign", "false");
    }

    public GitCommandResult Run(params string[] arguments)
    {
        var psi = new ProcessStartInfo
        {
            FileName = "git",
            WorkingDirectory = Path,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
            StandardOutputEncoding = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false)
        };

        foreach (string argument in arguments)
            psi.ArgumentList.Add(argument);

        using var process = Process.Start(psi) ?? throw new InvalidOperationException("Failed to start git.");
        string stdOut = process.StandardOutput.ReadToEnd();
        string stdErr = process.StandardError.ReadToEnd();
        process.WaitForExit();

        if (process.ExitCode != 0)
            throw new InvalidOperationException($"git {string.Join(' ', arguments)} failed (exit {process.ExitCode}): {stdErr}");

        return new GitCommandResult(stdOut, stdErr);
    }

    public string RunText(params string[] arguments) => Run(arguments).StdOut.Trim();

    public void WriteFile(string relativePath, string content) =>
        WriteBytes(relativePath, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false).GetBytes(content));

    public void WriteBytes(string relativePath, byte[] content)
    {
        string fullPath = System.IO.Path.Combine(Path, relativePath.Replace('/', System.IO.Path.DirectorySeparatorChar));
        string? directory = System.IO.Path.GetDirectoryName(fullPath);
        if (!string.IsNullOrEmpty(directory))
            Directory.CreateDirectory(directory);

        File.WriteAllBytes(fullPath, content);
    }

    public void Commit(string message)
    {
        Run("add", "-A");
        Run("commit", "-q", "--allow-empty", "-m", message);
    }

    public List<string> GetCommitHashes() =>
        RunText("rev-list", "--reverse", "HEAD").Split('\n', StringSplitOptions.RemoveEmptyEntries).ToList();

    public List<string> GetCommitMessages() =>
        RunText("log", "--reverse", "--format=%s").Split('\n', StringSplitOptions.RemoveEmptyEntries).ToList();

    public string GetTreeHash(string commitHash) => RunText("rev-parse", commitHash + "^{tree}");

    public void Dispose() => TestPipeline.TryDeleteDirectory(Path);
}

internal readonly record struct GitCommandResult(string StdOut, string StdErr);

/// <summary>Shared encode/decode plumbing for the tests.</summary>
internal static class TestPipeline
{
    public static string CreateTempDirectory()
    {
        string path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "GitPngWork_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(path);
        return path;
    }

    public static void TryDeleteDirectory(string path)
    {
        for (int attempt = 0; attempt < 3; attempt++)
        {
            try
            {
                if (!Directory.Exists(path))
                    return;

                ClearReadOnlyAttributes(path);
                Directory.Delete(path, recursive: true);
                return;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                Thread.Sleep(100);
            }
        }
    }

    /// <summary>git marks object and pack files read-only, which blocks a recursive delete.</summary>
    private static void ClearReadOnlyAttributes(string path)
    {
        foreach (string file in Directory.EnumerateFiles(path, "*", SearchOption.AllDirectories))
        {
            FileAttributes attributes = File.GetAttributes(file);
            if ((attributes & FileAttributes.ReadOnly) != 0)
                File.SetAttributes(file, attributes & ~FileAttributes.ReadOnly);
        }
    }

    /// <summary>Exports the commit range, compresses it and writes the PNG archive.</summary>
    public static (string WorkDirectory, string StagingDirectory, string PayloadPath, string PngPath) Encode(
        string repositoryPath,
        string? baseExclusive = null)
    {
        string workDirectory = CreateTempDirectory();
        string stagingDirectory = System.IO.Path.Combine(workDirectory, "staging");
        string payloadPath = System.IO.Path.Combine(workDirectory, "payload.br");
        string pngPath = System.IO.Path.Combine(workDirectory, "archive.png");

        GitService.ExportCommitRange(repositoryPath, baseExclusive, "HEAD", stagingDirectory, "source");
        CompressionService.CompressDirectoryToBrotli(stagingDirectory, payloadPath);
        PngNoiseEncoder.EncodePayloadFile(payloadPath, pngPath);

        return (workDirectory, stagingDirectory, payloadPath, pngPath);
    }

    /// <summary>Decodes the PNG back into an extracted archive staging directory.</summary>
    public static string Decode(string pngPath, string workDirectory)
    {
        string payloadPath = System.IO.Path.Combine(workDirectory, "decoded.br");
        PngNoiseEncoder.DecodePayloadToFile(pngPath, payloadPath);

        string zipPath = System.IO.Path.Combine(workDirectory, "decoded.zip");
        CompressionService.DecompressBrotliToZip(payloadPath, zipPath);

        string stagingDirectory = System.IO.Path.Combine(workDirectory, "restored");
        CompressionService.ExtractZip(zipPath, stagingDirectory);
        return stagingDirectory;
    }

    public static byte[] CreateBinaryPayload(int length, int seed = 1234)
    {
        var bytes = new byte[length];
        new Random(seed).NextBytes(bytes);
        return bytes;
    }
}

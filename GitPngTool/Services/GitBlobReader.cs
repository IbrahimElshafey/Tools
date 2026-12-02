using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Security.Cryptography;
using System.Text;

namespace GitPngTool.Services;

/// <summary>
/// Reads git blob contents through a single long lived <c>git cat-file --batch</c> process.
/// Blob bytes are never decoded as text, so binary files and non UTF-8 paths are preserved.
/// </summary>
internal sealed class GitBlobReader : IDisposable
{
    private readonly Process _process;
    private readonly Stream _stdin;
    private readonly Stream _stdout;

    public GitBlobReader(string repositoryPath)
    {
        var psi = new ProcessStartInfo
        {
            FileName = "git",
            Arguments = "cat-file --batch",
            WorkingDirectory = repositoryPath,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true
        };

        _process = Process.Start(psi) ?? throw new InvalidOperationException("Failed to start 'git cat-file --batch'.");
        _stdin = _process.StandardInput.BaseStream;
        _stdout = _process.StandardOutput.BaseStream;
    }

    /// <summary>
    /// Writes the blob to <paramref name="destinationPath"/> and returns its length.
    /// <paramref name="sha256Hex"/> receives the lowercase SHA-256 of the written bytes.
    /// </summary>
    public long WriteBlobToFile(string blobSha, string destinationPath, out string sha256Hex)
    {
        byte[] request = Encoding.ASCII.GetBytes(blobSha + "\n");
        _stdin.Write(request, 0, request.Length);
        _stdin.Flush();

        string header = ReadAsciiLine();
        string[] parts = header.Split(' ');
        if (parts.Length < 3 || parts[1] != "blob")
            throw new InvalidOperationException($"git cat-file returned '{header}' for object '{blobSha}'.");

        long size = long.Parse(parts[2], CultureInfo.InvariantCulture);

        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        using (var file = new FileStream(destinationPath, FileMode.Create, FileAccess.Write, FileShare.None, 81920))
        {
            CopyExact(_stdout, file, size, hash);
        }

        // git cat-file terminates every object with a newline.
        if (_stdout.ReadByte() < 0)
            throw new IOException("Unexpected end of git cat-file output.");

        sha256Hex = Convert.ToHexString(hash.GetHashAndReset()).ToLowerInvariant();
        return size;
    }

    private string ReadAsciiLine()
    {
        var builder = new StringBuilder(64);
        while (true)
        {
            int value = _stdout.ReadByte();
            if (value < 0)
                throw new IOException("Unexpected end of git cat-file output.");
            if (value == '\n')
                return builder.ToString();
            builder.Append((char)value);
        }
    }

    private static void CopyExact(Stream source, Stream destination, long count, IncrementalHash hash)
    {
        byte[] buffer = new byte[81920];
        long remaining = count;
        while (remaining > 0)
        {
            int read = source.Read(buffer, 0, (int)Math.Min(buffer.Length, remaining));
            if (read <= 0)
                throw new IOException("Unexpected end of blob stream.");
            destination.Write(buffer, 0, read);
            hash.AppendData(buffer, 0, read);
            remaining -= read;
        }
    }

    public void Dispose()
    {
        try { _stdin.Dispose(); } catch { /* process already gone */ }
        try
        {
            if (!_process.WaitForExit(2000))
                _process.Kill(entireProcessTree: true);
        }
        catch { /* best effort */ }
        _process.Dispose();
    }
}

using System.IO;

namespace AlRajhiParser.Tests.Support;

/// <summary>A directory that exists only for one test, so no test writes next to the sources.</summary>
internal sealed class TempFolder : IDisposable
{
    public TempFolder()
    {
        Folder = Path.Combine(Path.GetTempPath(), "AlRajhiParser.Tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Folder);
    }

    public string Folder { get; }

    public string Combine(params string[] parts) => Path.Combine([Folder, .. parts]);

    /// <summary>Creates a file with the given text and returns its full path.</summary>
    public string Write(string name, string text)
    {
        var path = Combine(name);
        var directory = Path.GetDirectoryName(path);
        if (directory is not null) Directory.CreateDirectory(directory);

        File.WriteAllText(path, text);
        return path;
    }

    /// <summary>An empty file: the parser resolves paths through <see cref="File.Exists"/> first.</summary>
    public string Touch(string name) => Write(name, string.Empty);

    public void Dispose()
    {
        try
        {
            Directory.Delete(Folder, recursive: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // A leftover temp folder must never turn a green test red.
        }
    }
}

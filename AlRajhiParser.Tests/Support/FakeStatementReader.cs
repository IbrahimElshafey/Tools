using System.IO;
using AlRajhiParser.Core;

namespace AlRajhiParser.Tests.Support;

/// <summary>
/// A statement reader that hands back fixed rows, so a test can describe a statement - or a broken
/// one - without a PDF. <see cref="Fail"/> makes it throw for the named file.
/// </summary>
internal sealed class FakeStatementReader : IStatementReader
{
    private readonly Dictionary<string, IReadOnlyList<IReadOnlyList<string>>> _files = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Files whose read fails, with the message the failure carries.</summary>
    public Dictionary<string, string> Failures { get; } = new(StringComparer.OrdinalIgnoreCase);

    public FakeStatementReader Add(string path, params string[][] rows)
    {
        _files[path] = rows.Select(row => (IReadOnlyList<string>)row).ToList();
        return this;
    }

    public IReadOnlyList<IReadOnlyList<string>> Read(string path)
    {
        if (Failures.TryGetValue(path, out var message)) throw new InvalidDataException(message);
        if (_files.TryGetValue(path, out var rows)) return rows;

        throw new FileNotFoundException($"No rows were staged for '{path}'.", path);
    }
}

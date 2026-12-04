namespace AlRajhiParser.Core;

/// <summary>Turns one statement file into visual rows of text tokens.</summary>
public interface IStatementReader
{
    IReadOnlyList<IReadOnlyList<string>> Read(string path);
}

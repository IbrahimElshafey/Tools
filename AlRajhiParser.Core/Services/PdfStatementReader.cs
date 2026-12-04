using AlRajhiParser.Core.Parsing;

namespace AlRajhiParser.Core.Services;

/// <summary>The production reader: PdfPig, regrouped into visual rows.</summary>
public sealed class PdfStatementReader : IStatementReader
{
    public IReadOnlyList<IReadOnlyList<string>> Read(string path) => PdfRows.Read(path);
}

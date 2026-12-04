using AlRajhiParser.App.Services;
using AlRajhiParser.Core;
using AlRajhiParser.Core.Classification;

namespace AlRajhiParser.Tests.Support;

/// <summary>
/// Every seam the app's view models talk to, answered by the test instead of by Windows: no dialog is
/// shown, no clipboard is touched and no database is opened.
/// </summary>
internal sealed class FakeDialogService : IDialogService
{
    public IReadOnlyList<string> PdfFiles { get; set; } = [];

    public string? Folder { get; set; }

    public string? Database { get; set; }

    public string? CategoryFile { get; set; }

    public string? SaveFile { get; set; }

    public bool Confirmation { get; set; }

    public string? LastMessage { get; private set; }

    /// <summary>What the category prompt answers; <c>null</c> is the user cancelling it.</summary>
    public Func<string, IReadOnlyList<CategoryDefinition>, CategoryPick?>? Category { get; set; }

    /// <summary>The detail line the category prompt was shown with.</summary>
    public string? LastCategoryDetail { get; private set; }

    public IReadOnlyList<string> PickPdfFiles(string? startFolder) => PdfFiles;

    public string? PickFolder(string? startFolder) => Folder;

    public string? PickDatabase(string? startFolder) => Database;

    public string? PickCategoryFile(string? startFolder) => CategoryFile;

    public string? PickSaveFile(string suggestedPath, string filter) => SaveFile;

    public CategoryPick? PickCategory(string detail, string suggestedPattern, IReadOnlyList<CategoryDefinition> options)
    {
        LastCategoryDetail = detail;
        return Category?.Invoke(suggestedPattern, options);
    }

    public void ShowMessage(string title, string message) => LastMessage = message;

    public bool Confirm(string title, string message) => Confirmation;
}

/// <summary>Keeps whatever a page copies so the test can read it back.</summary>
internal sealed class FakeClipboardService : IClipboardService
{
    public string Text { get; private set; } = string.Empty;

    public void SetText(string text) => Text = text;
}

/// <summary>
/// Stands in for SQLite: it hands out the rows the test named and remembers what a save was given, so a
/// cancelled run can be shown to have written nothing.
/// </summary>
internal sealed class FakeStatementStore : IStatementStore
{
    public IReadOnlyList<StoredTransaction> Rows { get; set; } = [];

    public int SaveCount { get; private set; }

    public string? SavedPath { get; private set; }

    public IReadOnlyList<Transaction> SavedRows { get; private set; } = [];

    public Task<DatabaseResult> SaveAsync(string path, IReadOnlyList<Transaction> rows, CancellationToken ct)
    {
        SaveCount++;
        SavedPath = path;
        SavedRows = [.. rows];
        return Task.FromResult(new DatabaseResult(rows.Count, 0, rows.Count));
    }

    public Task<IReadOnlyList<StoredTransaction>> LoadAsync(string path, CancellationToken ct)
        => Task.FromResult(Rows);

    public Task<DatabaseResult> RecategorizeAsync(string path, ICategoryClassifier classifier, CancellationToken ct)
        => Task.FromResult(new DatabaseResult(0, Rows.Count, Rows.Count));
}

/// <summary>A parser whose work is the test's delegate, so no PDF is ever read.</summary>
internal sealed class FakeParser : IStatementParser
{
    private readonly Func<IReadOnlyList<string>, CancellationToken, ParseResult> _parse;

    public FakeParser(Func<IReadOnlyList<string>, CancellationToken, ParseResult> parse)
    {
        ArgumentNullException.ThrowIfNull(parse);
        _parse = parse;
    }

    public ParseResult Parse(
        IReadOnlyList<string> files,
        ParseOptions options,
        IProgress<ParseProgress>? progress = null,
        CancellationToken cancellationToken = default)
        => _parse(files, cancellationToken);

    /// <summary>A run that reports the given movements, one statement per file.</summary>
    public static FakeParser Returning(params Transaction[] rows)
        => new((files, _) => new ParseResult(
            [.. files.Select(path => new Statement(path, rows))],
            rows,
            [],
            0,
            0));

    /// <summary>A run that never finishes until it is cancelled, for the cancel path.</summary>
    public static FakeParser Blocking(TimeSpan limit)
        => new((files, cancellationToken) =>
        {
            cancellationToken.WaitHandle.WaitOne(limit);
            cancellationToken.ThrowIfCancellationRequested();
            return new ParseResult([], [], [], 0, 0);
        });
}

/// <summary>The parser factory: one fixed parser, or none when the test is about missing rules.</summary>
internal sealed class FakeParserFactory : IStatementParserFactory
{
    private readonly IStatementParser? _parser;

    public FakeParserFactory(IStatementParser? parser) => _parser = parser;

    public IStatementParser? Create() => _parser;
}

/// <summary>Counts the rebuilds the shell asks for, which is how the filter debounce is observed.</summary>
internal sealed class FakeReportModelFactory : IReportModelFactory
{
    /// <summary>
    /// The build the test wants back. Unset means every filter matches nothing, which is the empty
    /// state; a test that wants pages full of figures names the model here.
    /// </summary>
    public Func<ReportFilter, IReadOnlyList<StoredTransaction>, ReportBuild>? Build { get; set; }

    public int BuildCount { get; private set; }

    public ReportFilter? LastFilter { get; private set; }

    public Task<ReportBuild> BuildAsync(
        string databaseFile,
        IReadOnlyList<StoredTransaction> rows,
        ReportFilter filter,
        ICategoryClassifier classifier,
        CancellationToken cancellationToken)
    {
        BuildCount++;
        LastFilter = filter;
        return Task.FromResult(Build?.Invoke(filter, rows) ?? ReportBuild.Empty);
    }
}

/// <summary>Records the export instead of writing a PDF.</summary>
internal sealed class FakeRenderer : IReportRenderer
{
    public ReportModel? Rendered { get; private set; }

    public Task<string> RenderAsync(ReportModel model, string outputPath, CancellationToken ct)
    {
        Rendered = model;
        return Task.FromResult(outputPath);
    }
}

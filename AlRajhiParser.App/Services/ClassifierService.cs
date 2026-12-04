using System.IO;
using AlRajhiParser.Core;
using AlRajhiParser.Core.Classification;
using AlRajhiParser.Core.Services;

namespace AlRajhiParser.App.Services;

/// <summary>
/// Holds the rules in force. The file can be re-picked or reloaded while the app runs, so nothing keeps a
/// classifier of its own; every caller asks the service for the current one.
/// </summary>
public sealed class ClassifierService
{
    private readonly List<string> _warnings = [];

    public CategoryClassifier? Current { get; private set; }

    public string? FilePath { get; private set; }

    public int RuleCount => Current?.RuleCount ?? 0;

    public IReadOnlyList<string> Warnings => _warnings;

    /// <summary>
    /// Loads <paramref name="path"/>, or the file next to the executable when none is given. Returns
    /// <c>false</c> when the rules could not be read; <see cref="Warnings"/> then says why.
    /// </summary>
    public bool Load(string? path = null)
    {
        _warnings.Clear();

        var target = path ?? CategoryClassifier.Locate();
        if (target is null)
        {
            _warnings.Add($"لم يتم العثور على {CategoryClassifier.FileName}؛ اختر ملف التصنيف.");
            return false;
        }

        try
        {
            Current = CategoryClassifier.Load(target, message => _warnings.Add(message));
            FilePath = target;
            return true;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            _warnings.Add(exception.Message);
            return false;
        }
    }
}

/// <summary>Creates a parser bound to the rules in force, so a reloaded category file takes effect.</summary>
public interface IStatementParserFactory
{
    /// <summary>The parser, or <c>null</c> when no rules could be loaded.</summary>
    IStatementParser? Create();
}

/// <inheritdoc />
public sealed class StatementParserFactory : IStatementParserFactory
{
    private readonly ClassifierService _classifier;

    public StatementParserFactory(ClassifierService classifier)
    {
        ArgumentNullException.ThrowIfNull(classifier);
        _classifier = classifier;
    }

    public IStatementParser? Create()
        => _classifier.Current is { } current ? new StatementParser(new PdfStatementReader(), current) : null;
}

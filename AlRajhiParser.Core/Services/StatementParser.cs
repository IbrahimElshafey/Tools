using System.Globalization;
using AlRajhiParser.Core.Classification;
using AlRajhiParser.Core.Text;

namespace AlRajhiParser.Core.Services;

/// <summary>
/// Turns statement files into movements. A folder of statements is expected to contain junk, so
/// expected failures are collected as <see cref="ParseWarning"/>s instead of thrown, and a file that
/// yields nothing costs only its own rows.
///
/// The statement has no transaction lines: it prints one block per movement, the description on the
/// row above the amounts and the notes below them, so a movement is assembled from a whole block
/// rather than from a row.
/// </summary>
public sealed class StatementParser : IStatementParser
{
    private readonly IStatementReader _reader;
    private readonly ICategoryClassifier _classifier;
    private readonly IReadOnlyList<string> _searchFolders;

    public StatementParser(
        IStatementReader reader,
        ICategoryClassifier classifier,
        IReadOnlyList<string>? searchFolders = null)
    {
        ArgumentNullException.ThrowIfNull(reader);
        ArgumentNullException.ThrowIfNull(classifier);

        _reader = reader;
        _classifier = classifier;
        _searchFolders = searchFolders ?? StatementFiles.DefaultFolders();
    }

    public ParseResult Parse(
        IReadOnlyList<string> files,
        ParseOptions options,
        IProgress<ParseProgress>? progress = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(files);
        ArgumentNullException.ThrowIfNull(options);

        var statements = new List<Statement>();
        var warnings = new List<ParseWarning>();
        var failed = 0;

        for (var index = 0; index < files.Count; index++)
        {
            cancellationToken.ThrowIfCancellationRequested();

            var input = files[index];
            var path = StatementFiles.Resolve(input, _searchFolders);

            if (!File.Exists(path))
            {
                warnings.Add(new ParseWarning(WarningSeverity.Error, "", $"File not found: {path}"));
                if (StatementFiles.IsBareName(input) && _searchFolders.Count > 1)
                {
                    warnings.Add(new ParseWarning(
                        WarningSeverity.Error,
                        "",
                        $"Looked next to the executable ('{_searchFolders[0]}') and in the current directory ('{_searchFolders[1]}')."));
                }

                failed++;
                continue;
            }

            progress?.Report(new ParseProgress(path, index + 1, files.Count, ParseStage.Reading));

            var (statement, unreadable) = ParseFile(path, options, warnings, progress, cancellationToken);
            if (unreadable)
            {
                failed++;
                continue;
            }

            if (statement is not null) statements.Add(statement);
        }

        var (transactions, duplicates) = Deduplicate(statements.SelectMany(statement => statement.Visible));

        return new ParseResult(statements, transactions, warnings, duplicates, failed);
    }

    /// <summary>
    /// A file that cannot be read is a failure; a file that reads but holds no transactions is neither
    /// a statement nor a failure, so the caller can tell 'unreadable' from 'nothing to parse'.
    /// </summary>
    private (Statement? Statement, bool Unreadable) ParseFile(
        string path,
        ParseOptions options,
        List<ParseWarning> warnings,
        IProgress<ParseProgress>? progress,
        CancellationToken cancellationToken)
    {
        List<IReadOnlyList<string>> rows;
        try
        {
            rows = _reader.Read(path).Where(row => !IsFurniture(row)).ToList();
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            warnings.Add(new ParseWarning(WarningSeverity.Error, path, $"Could not read '{path}': {ex.Message}"));
            return (null, true);
        }

        progress?.Report(new ParseProgress(path, 0, 0, ParseStage.Extracting));

        var anchors = new List<int>();
        for (var i = 0; i < rows.Count; i++)
        {
            if (IsTransactionRow(rows[i])) anchors.Add(i);
        }

        if (anchors.Count == 0)
        {
            warnings.Add(new ParseWarning(
                WarningSeverity.Warning,
                path,
                "No transactions found - is this an Al Rajhi account statement PDF?"));
            return (null, false);
        }

        var previousBalance = ReadBalance(rows, "Opening");
        var closing = ReadBalance(rows, "Closing");
        var account = ReadAccountNumber(rows);
        var transactions = new List<Transaction>(anchors.Count);

        for (var index = 0; index < anchors.Count; index++)
        {
            cancellationToken.ThrowIfCancellationRequested();

            var anchor = anchors[index];
            var previousAnchor = index > 0 ? anchors[index - 1] : -1;

            // The row directly above a transaction row holds its description; everything below the
            // transaction row, up to the next description row, belongs to the same transaction.
            var start = anchor - 1 > previousAnchor ? anchor - 1 : anchor;
            var end = index + 1 < anchors.Count ? Math.Max(anchors[index + 1] - 1, anchor + 1) : rows.Count;

            // Amounts on the anchor row follow the column header order: balance, credit, debit.
            var amounts = rows[anchor].Where(Numbers.IsAmount).Select(Numbers.ParseAmount).ToArray();
            var (balance, credit, debit) = (amounts[0], amounts[1], amounts[2]);
            var amount = credit - debit;

            var date = rows[anchor].FirstOrDefault(Numbers.IsDate)
                       ?? rows.Skip(start).Take(end - start).SelectMany(row => row).FirstOrDefault(Numbers.IsDate)
                       ?? "";
            date = Numbers.Normalize(date);

            if (previousBalance is { } expectedBalance && expectedBalance + amount != balance)
            {
                warnings.Add(new ParseWarning(
                    WarningSeverity.Warning,
                    path,
                    $"Balance mismatch at {date}: expected {Format(expectedBalance + amount)}, statement shows {Format(balance)}."));
            }

            previousBalance = balance;

            var type = start < anchor ? string.Join(' ', rows[start]) : string.Empty;
            var notes = rows.Skip(anchor + 1).Take(end - anchor - 1).Select(row => string.Join(' ', row)).ToList();

            // The statement line is the whole block: the description row above the amount row, whatever
            // else sits on the amount row (note/reference/time fragments) and every note row below it.
            var extras = rows[anchor]
                .Where(token => !Numbers.IsAmount(token) && token != "SAR" && !Numbers.IsDate(token))
                .ToList();

            // Note and time fragments carry a "label:" prefix; a bare fragment is the first part of a
            // merchant name the PDF wrapped onto the amount row ("AL-" + "OTHAIM MARKETS COMP, RIYADH, SA").
            var fragments = extras.Where(token => !token.Contains(':')).ToList();
            var rest = notes;

            var details = new List<string>();
            if (type.Length > 0) details.Add(type);

            if (fragments.Count > 0 && rest.Count > 0)
            {
                var prefix = string.Join(' ', fragments);
                details.Add(prefix.EndsWith('-') ? prefix + rest[0] : $"{prefix} {rest[0]}");
                rest = rest.Skip(1).ToList();
            }
            else
            {
                details.AddRange(fragments);
            }

            details.AddRange(extras.Where(token => token.Contains(':')));
            details.AddRange(rest);

            var detailParts = details
                .Select(ArabicText.ToLogical)
                .Select(ArabicText.FixLabel)
                .Where(detail => detail.Length > 0)
                .ToList();
            var description = string.Join(" | ", detailParts);

            // The row above the amount row is the classification; the rest of the block carries the
            // time and the note, which the workbook keeps in their own columns.
            var parsedDetails = type.Length > 0
                ? DetailsParser.Split(detailParts[0], detailParts.Skip(1))
                : DetailsParser.Split(string.Empty, detailParts);

            // Parsing and re-classification build the same text from the same three columns, so a row
            // classified twice cannot end up in two categories.
            var classification = _classifier.Classify(
                CategoryMatch.Text(parsedDetails.Type, parsedDetails.Note, description), amount);
            var merchant = Merchants.Extract(parsedDetails.Type, parsedDetails.Note, description);

            transactions.Add(new Transaction(
                date, description, amount, classification, merchant, balance, parsedDetails, account));
        }

        if (closing is { } expectedClosing && previousBalance is { } parsedClosing && expectedClosing != parsedClosing)
        {
            warnings.Add(new ParseWarning(
                WarningSeverity.Warning,
                path,
                $"Closing balance mismatch: statement says {Format(expectedClosing)}, parsed {Format(parsedClosing)}."));
        }

        // Excluded transactions stay in the parse (balances are still reconciled) but are left out of
        // the tab-separated output. The workbook mirrors the statement, so it is never filtered.
        var visible = options.ApplyExclusions ? Visible(transactions) : transactions;

        var hidden = transactions.Count - visible.Count;
        if (hidden > 0)
        {
            warnings.Add(new ParseWarning(WarningSeverity.Info, path, HiddenMessage(hidden)));
        }

        progress?.Report(new ParseProgress(path, 0, 0, ParseStage.Classifying));

        return (new Statement(path, visible), false);
    }

    private List<Transaction> Visible(List<Transaction> transactions)
        => transactions
            .Where(transaction => !_classifier.IsCategoryExcluded(transaction.Category)
                                  && !_classifier.IsDescriptionExcluded(transaction.Description)
                                  && !(_classifier.ExcludeNonNegative && transaction.Amount >= 0))
            .ToList();

    private string HiddenMessage(int hidden)
    {
        var filters = new List<string>();
        if (_classifier.CategoryExclusions.Count > 0)
            filters.Add($"categories: {string.Join(", ", _classifier.CategoryExclusions)}");
        if (_classifier.DescriptionExclusions.Count > 0)
            filters.Add($"descriptions: {string.Join(", ", _classifier.DescriptionExclusions)}");
        if (_classifier.ExcludeNonNegative) filters.Add("non-negative amounts");

        return $"{Count(hidden)} hidden by the exclusion filters ({string.Join("; ", filters)}).";
    }

    // The balance column makes a transaction unique: two real movements never leave the same balance.
    private static (List<Transaction> Unique, int Skipped) Deduplicate(IEnumerable<Transaction> source)
    {
        var seen = new HashSet<(string, string, string, string, decimal, decimal)>();
        var unique = new List<Transaction>();
        var skipped = 0;

        foreach (var transaction in source)
        {
            var key = (transaction.Account, transaction.Date, transaction.Details.Time,
                transaction.Details.Note, transaction.Amount, transaction.Balance);

            if (seen.Add(key)) unique.Add(transaction);
            else skipped++;
        }

        return (unique, skipped);
    }

    private static string Format(decimal value) => value.ToString("0.00", CultureInfo.InvariantCulture);

    private static string Count(int value) => value == 1 ? "1 transaction" : $"{value} transactions";

    private static decimal? ReadBalance(List<IReadOnlyList<string>> rows, string label)
    {
        // The label shares its row with the figure, so it is a cell that contains it rather than a cell
        // that equals it: 'Opening Balance' and '1000.00' are two cells of the same row.
        var row = rows.FirstOrDefault(candidate =>
            candidate.Any(cell => cell.Contains(label, StringComparison.OrdinalIgnoreCase)));
        var token = row?.LastOrDefault(Numbers.IsAmount);
        return token is null ? null : Numbers.ParseAmount(token);
    }

    // The account number sits in the header block, on the row labelled 'رقم الحساب' / 'Account Number'.
    private static string ReadAccountNumber(List<IReadOnlyList<string>> rows)
    {
        foreach (var row in rows)
        {
            var logical = row.Select(ArabicText.ToLogical).ToList();
            var isAccountRow = row.Contains("Account", StringComparer.OrdinalIgnoreCase)
                               && row.Contains("Number", StringComparer.OrdinalIgnoreCase)
                               || logical.Contains("رقم") && logical.Contains("الحساب");
            if (!isAccountRow) continue;

            var number = row
                .Select(token => new string(Numbers.Normalize(token).Where(char.IsDigit).ToArray()))
                .FirstOrDefault(digits => digits.Length >= 6);
            if (number is not null) return number;
        }

        return "";
    }

    private static bool IsTransactionRow(IReadOnlyList<string> row)
        => row.Count(Numbers.IsAmount) == 3 && row.Count(token => token == "SAR") == 3;

    private static bool IsFurniture(IReadOnlyList<string> row)
    {
        var text = string.Join(' ', row);

        if (text.StartsWith("Ref.", StringComparison.OrdinalIgnoreCase)) return true;                // page header
        if (text.StartsWith("This document is confidential", StringComparison.OrdinalIgnoreCase)) return true;
        if (text.Contains("responsibility of the holder", StringComparison.OrdinalIgnoreCase)) return true;
        if (row.All(token => token.All(char.IsAsciiDigit))) return true;                              // page number

        var logical = ArabicText.ToLogical(text);
        if (logical.StartsWith("Notes", StringComparison.OrdinalIgnoreCase)) return true;             // footer heading
        if (logical.Contains("الرصيد") && logical.Contains("مدين")) return true;                      // column header
        if (logical.Contains("مسؤولية")) return true;                                                 // confidentiality footer

        return false;
    }
}

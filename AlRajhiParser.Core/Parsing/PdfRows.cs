using UglyToad.PdfPig;
using UglyToad.PdfPig.Content;

namespace AlRajhiParser.Core.Parsing;

/// <summary>
/// The statement has no text lines: <see cref="Page.Text"/> returns the whole page as one blob.
/// Words are therefore regrouped into visual rows using their vertical position.
/// </summary>
public static class PdfRows
{
    // Words of one row share a baseline; consecutive rows are at least ~5pt apart.
    private const double RowTolerance = 2.0;

    public static IReadOnlyList<IReadOnlyList<string>> Read(string path)
    {
        var rows = new List<IReadOnlyList<string>>();

        using var document = PdfDocument.Open(path);
        foreach (var page in document.GetPages())
        {
            var currentRow = new List<Word>();
            var baseline = double.NaN;

            foreach (var word in page.GetWords()
                         .OrderByDescending(w => w.BoundingBox.Bottom)
                         .ThenBy(w => w.BoundingBox.Left))
            {
                if (currentRow.Count > 0 && Math.Abs(word.BoundingBox.Bottom - baseline) <= RowTolerance)
                {
                    currentRow.Add(word);
                    continue;
                }

                AddRow(currentRow, rows);
                currentRow = [word];
                baseline = word.BoundingBox.Bottom;
            }

            AddRow(currentRow, rows);
        }

        return rows;
    }

    private static void AddRow(List<Word> words, List<IReadOnlyList<string>> rows)
    {
        if (words.Count == 0) return;

        var tokens = words
            .OrderBy(w => w.BoundingBox.Left)
            .Select(w => w.Text)
            .Where(t => !string.IsNullOrWhiteSpace(t))
            .ToArray();

        if (tokens.Length > 0) rows.Add(tokens);
    }
}

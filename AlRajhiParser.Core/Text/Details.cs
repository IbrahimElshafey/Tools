using System.Text.RegularExpressions;

namespace AlRajhiParser.Core.Text;

/// <summary>
/// The "تفاصيل العملية" cell always holds three parts: the classification on the first line, then
/// the time and the note. The labels extract as "value:label", so each fragment is matched by its
/// label once <see cref="ArabicText"/> has put it back in logical order.
/// </summary>
public static class DetailsParser
{
    private static readonly Regex TimeRx = new(
        @"الوقت\s*:\s*(?<value>\d{1,2}:\d{2}(?::\d{2})?)",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    private static readonly Regex NoteRx = new(
        @"ملاحظة\s*:\s*",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    private static readonly Regex SeparatorsRx = new(
        @"\s*\|\s*",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    private static readonly Regex SpacesRx = new(
        @"\s{2,}",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    /// <summary>
    /// Splits the details block into the classification, the time and the note. <paramref name="type"/>
    /// is the row above the amount row; <paramref name="parts"/> are the remaining fragments of the
    /// block (note and time labels, bare merchant-name fragments and the wrapped note rows) in the
    /// order the statement lays them out.
    /// </summary>
    public static TransactionDetails Split(string type, IEnumerable<string> parts)
    {
        string? time = null;
        var note = new List<string>();

        foreach (var part in parts)
        {
            var text = part;

            // A fragment can carry both labels ("… الوقت: 14:10:50 ملاحظة: Riyadh"), so the time is
            // taken out first and the note label is only stripped, never used to cut the fragment.
            var timeMatch = TimeRx.Match(text);
            if (timeMatch.Success)
            {
                time ??= timeMatch.Groups["value"].Value;
                text = TimeRx.Replace(text, " ");
            }

            text = Clean(NoteRx.Replace(text, " "));
            if (text.Length == 0 || text == "ملاحظة") continue;

            note.Add(text);
        }

        return new TransactionDetails(Clean(type), time ?? string.Empty, Clean(string.Join(' ', note)));
    }

    private static string Clean(string text)
        => SpacesRx.Replace(SeparatorsRx.Replace(text, " "), " ").Trim(' ', ',', '|', ':');
}

public sealed record TransactionDetails(string Type, string Time, string Note);

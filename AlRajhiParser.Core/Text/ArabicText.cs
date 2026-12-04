using System.Text;

namespace AlRajhiParser.Core.Text;

/// <summary>
/// Al Rajhi statements embed Arabic as visual-order presentation forms (glyph shapes)
/// instead of logical-order letters. Text has to be reversed back and decomposed into
/// base letters before it can be displayed or matched against keywords.
/// </summary>
public static class ArabicText
{
    public static string ToLogical(string text)
    {
        if (string.IsNullOrEmpty(text)) return string.Empty;

        var tokens = text.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        for (var i = 0; i < tokens.Length; i++)
            tokens[i] = FixToken(tokens[i]);

        // Words of an RTL run come out left-to-right, which is the reverse of their logical order.
        var runStart = -1;
        for (var i = 0; i <= tokens.Length; i++)
        {
            if (i < tokens.Length && IsArabic(tokens[i]))
            {
                if (runStart < 0) runStart = i;
                continue;
            }

            if (runStart >= 0)
            {
                Array.Reverse(tokens, runStart, i - runStart);
                runStart = -1;
            }
        }

        return string.Join(' ', tokens);
    }

    public static bool IsArabic(string value) => value.Any(IsArabicLetter);

    /// <summary>
    /// Statement cells are laid out right to left, so a label cell extracts as "value:label" while
    /// the reader sees "label: value" (e.g. ",15:57:50:الوقت" is really "الوقت: 15:57:50").
    /// </summary>
    public static string FixLabel(string text)
    {
        if (!text.Contains(':')) return text;

        var words = text.Split(' ');
        for (var i = 0; i < words.Length; i++)
            words[i] = FixWordLabel(words[i]);

        return string.Join(' ', words);
    }

    private static string FixWordLabel(string word)
    {
        var colon = word.LastIndexOf(':');
        if (colon <= 0) return word;

        var label = word[(colon + 1)..];
        if (label.Length == 0 || !label.All(IsArabicLetter)) return word;

        var value = word[..colon].Trim(' ', ',', ':');
        return value.Length == 0 ? label : $"{label}: {value}";
    }

    private static string FixToken(string token)
    {
        if (!token.Any(IsPresentationForm)) return token;

        // Reverse only the presentation-form runs so embedded ASCII (references, IBANs) keeps its order.
        var chars = token.ToCharArray();
        var runStart = -1;
        for (var i = 0; i <= chars.Length; i++)
        {
            if (i < chars.Length && IsPresentationForm(chars[i]))
            {
                if (runStart < 0) runStart = i;
                continue;
            }

            if (runStart >= 0)
            {
                Array.Reverse(chars, runStart, i - runStart);
                runStart = -1;
            }
        }

        return new string(chars).Normalize(NormalizationForm.FormKC);
    }

    private static bool IsPresentationForm(char c) => c is (>= '\uFB50' and <= '\uFDFF') or (>= '\uFE70' and <= '\uFEFF');

    private static bool IsArabicLetter(char c) => c is (>= '\u0600' and <= '\u06FF') or (>= '\u0750' and <= '\u077F') or (>= '\u08A0' and <= '\u08FF');
}

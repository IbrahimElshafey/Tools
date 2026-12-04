using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace AlRajhiParser.Core.Text;

// Amounts and dates are usually written in invariant form, but a statement can carry Arabic-Indic
// digits or the Arabic separators (٬ thousands, ٫ decimal), so every token is normalised first.
public static class Numbers
{
    private static readonly Regex AmountRx = new(@"^-?\d[\d,]*\.\d{2}$", RegexOptions.Compiled | RegexOptions.CultureInvariant);
    private static readonly Regex DateRx = new(@"^\d{4}/\d{2}/\d{2}$", RegexOptions.Compiled | RegexOptions.CultureInvariant);

    public static bool IsAmount(string token) => AmountRx.IsMatch(Normalize(token));

    public static bool IsDate(string token) => DateRx.IsMatch(Normalize(token));

    public static decimal ParseAmount(string token)
        => decimal.Parse(Normalize(token), NumberStyles.Number, CultureInfo.InvariantCulture);

    // Arabic-Indic and extended Arabic-Indic digits become ASCII digits; the Arabic separators,
    // the minus sign and the direction marks are mapped to the characters the patterns expect.
    public static string Normalize(string token)
    {
        if (token.Length == 0) return token;

        var builder = new StringBuilder(token.Length);
        var changed = false;

        foreach (var c in token)
        {
            switch (c)
            {
                case >= '\u0660' and <= '\u0669':
                    builder.Append((char)('0' + (c - '\u0660')));
                    changed = true;
                    break;
                case >= '\u06F0' and <= '\u06F9':
                    builder.Append((char)('0' + (c - '\u06F0')));
                    changed = true;
                    break;
                case '\u066B':
                    builder.Append('.');
                    changed = true;
                    break;
                case '\u066C':
                case '\u060C':
                    builder.Append(',');
                    changed = true;
                    break;
                case '\u2212':
                    builder.Append('-');
                    changed = true;
                    break;
                case '\u00A0':
                case '\u2009':
                case '\u202F':
                case '\u200E':
                case '\u200F':
                    changed = true;
                    break;
                default:
                    builder.Append(c);
                    break;
            }
        }

        return changed ? builder.ToString() : token;
    }
}

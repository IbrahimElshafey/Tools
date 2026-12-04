using System.Text.RegularExpressions;

namespace AlRajhiParser.Core.Text;

/// <summary>
/// The merchant behind a row, dug out of the statement note. The note is the cleanest field: it holds
/// 'MERCHANT NAME, CITY, SA (terminal-reference)' for a card payment, 'Online Purchase from MERCHANT,
/// City' for an internet payment and 'NAME/REFERENCE' for a transfer. The name is only used for
/// reporting and drill-down, so the extraction is best effort and never fails.
/// </summary>
public static class Merchants
{
    /// <summary>Placeholder for a row whose note carries no name at all.</summary>
    public const string Unknown = "(غير معروف)";

    private const int MaxLength = 60;

    // '(...)' holds the terminal reference and the acquirer id, never part of the name.
    private static readonly Regex ParentheticalRx = new(@"\([^)]*\)", RegexOptions.Compiled | RegexOptions.CultureInvariant);

    // Card masks such as '2714******484783'.
    private static readonly Regex CardMaskRx = new(@"\d{4}\*+\d+", RegexOptions.Compiled | RegexOptions.CultureInvariant);

    // Long digit runs are references: transfer ids, IBAN tails, terminal ids.
    private static readonly Regex LongDigitsRx = new(@"\d{7,}", RegexOptions.Compiled | RegexOptions.CultureInvariant);

    // 'Online Purchase from', 'Online Purchase', 'Payment', 'B2B', 'W'/'I' prefixes the bank adds.
    private static readonly Regex PrefixRx = new(
        @"^\s*(?:Online\s+Purchase(?:\s+from)?|Payment|Purchase|B2B|W|I#?\d*)\b[-\s]*",
        RegexOptions.Compiled | RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    // The statement ends a card note with the city and the country: 'PANDA RETAIL CO, RIYADH, SA'.
    private static readonly Regex CityRx = new(
        @"[,\s]+(?:RIYADH|MADINA|MEDINA|JEDDAH|MAKKAH|DAMMAM|KHOBAR|QATIF|BURAIDAH|JUBAIL|HAFR ALBATIN|OQLAT ASSOKOO|QUAIEYYAH|KHAFJY|DHULAM|ABHA|TABUK|TAIF|YANBU|HOFUF|BURAYDAH|SA|KSA)\b.*$",
        RegexOptions.Compiled | RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    // 'ملاحظة:' / 'الوقت:' labels the parser leaves on a wrapped note row.
    private static readonly Regex LabelRx = new(
        @"\b(?:ملاحظة|الوقت)\b\s*:?",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    private static readonly Regex SeparatorsRx = new(
        @"\s*[:|/]+\s*",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    // A card note can start with the acquirer id and the terminal id, closed by a lone ')':
    // '324919003466-1142476800140457) COMPANY AWAMIL ALILIMT'. The '(' was lost to the PDF wrap.
    private static readonly Regex ReferencePrefixRx = new(
        @"^[\s\d-]*\)\s*",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    private static readonly Regex SpacesRx = new(@"\s{2,}", RegexOptions.Compiled | RegexOptions.CultureInvariant);

    // A transfer between the holder's own accounts: 'NAME W-/TOACCT/<account>TO' or 'NAME N-/FRACCT/<account>FR'.
    private static readonly Regex OwnAccountRx = new(
        @"^(?<name>.*?)[WN]-?/(?:TO|FR)ACCT/",
        RegexOptions.Compiled | RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    /// <summary>
    /// Rows whose note is nothing but a reference ('W#065-3966543929'): the statement's own
    /// classification is the only thing left to name them by.
    /// </summary>
    private static readonly (string Fragment, string Name)[] TypeNames =
    [
        ("خصم مستحقات البطاقات", "بطاقة ائتمانية"),
        ("مدفوعات فيزا", "بطاقة ائتمانية"),
        ("فواتير نظام سداد", "سداد"),
        ("أمر مستديم", "أمر مستديم"),
        ("الصراف الآلي - سحب", "صراف آلي"),
        ("الصراف الالي - إيداع", "صراف آلي"),
        ("عملية ادخار تلقائي", "ادخار تلقائي"),
        ("التحويل التلقائي", "تحويل تلقائي"),
        ("إضافة راتب", "راتب"),
        ("حوالات سريع الواردة", "حوالة واردة"),
        ("حوالات فورية واردة", "حوالة واردة"),
    ];

    public static string Extract(string type, string note, string description)
    {
        var source = string.IsNullOrWhiteSpace(note) ? description : note;
        if (string.IsNullOrWhiteSpace(source)) return Fallback(type);

        var ownAccount = OwnAccountRx.Match(source);
        if (ownAccount.Success) return Clean(ownAccount.Groups["name"].Value) ?? Fallback(type);

        // A card note ends with the merchant, the city and the country: 'PANDA RETAIL CO, RIYADH, SA
        // (110421023945-…)'. Taking that third-from-last field is more reliable than cleaning the
        // whole note, which starts with the acquirer's reference ('SABS2I23 -422012256038) bf128…').
        if (TrailingName(source) is { } named) return named;

        // Nothing but punctuation and references is left: name the row after its classification.
        var cleaned = Normalize(source);
        if (cleaned is null) return Named(type) ?? Fallback(type);

        return cleaned;
    }

    // '…, MERCHANT, CITY, SA' - the merchant is the field before the city.
    private static string? TrailingName(string note)
    {
        var fields = note.Split(',');
        if (fields.Length < 3) return null;
        if (!fields[^1].TrimStart().StartsWith("SA", StringComparison.OrdinalIgnoreCase)) return null;

        return Normalize(fields[^3]);
    }

    // The cleanup chain every merchant name goes through, so the trailing field and the whole note
    // are read the same way.
    private static string? Normalize(string value)
    {
        var text = ParentheticalRx.Replace(value, " ");
        text = CardMaskRx.Replace(text, " ");
        text = ReferencePrefixRx.Replace(text, " ");
        text = PrefixRx.Replace(text, " ");
        text = LongDigitsRx.Replace(text, " ");
        text = CityRx.Replace(text, "");
        text = LabelRx.Replace(text, " ");
        text = SeparatorsRx.Replace(text, " ");
        text = SpacesRx.Replace(text, " ").Trim(' ', ',', ':', '|', '-', '/', '.', '(', ')');

        var cleaned = Clean(text);
        return cleaned is null || !cleaned.Any(char.IsLetter) ? null : cleaned;
    }

    private static string? Named(string type)
        => TypeNames.FirstOrDefault(entry => type.Contains(entry.Fragment, StringComparison.OrdinalIgnoreCase)).Name;


    // A merchant name kept short enough to read in a report column.
    private static string? Clean(string value)
    {
        var text = SpacesRx.Replace(value, " ").Trim(' ', ',', ':', '|', '-', '/', '.', '(', ')');
        if (text.Length == 0) return null;
        return text.Length > MaxLength ? text[..MaxLength].TrimEnd() : text;
    }

    private static string Fallback(string type)
    {
        var text = Clean(type) ?? Named(type);
        return text ?? Unknown;
    }
}

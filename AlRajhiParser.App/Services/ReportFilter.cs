using System.Globalization;
using AlRajhiParser.Core;
using AlRajhiParser.Core.Classification;

namespace AlRajhiParser.App.Services;

/// <summary>
/// What the user narrowed the report down to. Every page is built from the filtered rows, so a filter
/// never changes a number on its own page only — it changes the same figure everywhere.
/// </summary>
public sealed record ReportFilter
{
    private readonly DateOnly? _from;
    private readonly DateOnly? _to;
    private readonly string? _fromText;
    private readonly string? _toText;

    /// <summary>Inclusive lower bound; rows are stored as ISO dates so the comparison is ordinal text.</summary>
    public DateOnly? From
    {
        get => _from;
        init
        {
            _from = value;
            _fromText = Iso(value);
        }
    }

    /// <summary>Inclusive upper bound.</summary>
    public DateOnly? To
    {
        get => _to;
        init
        {
            _to = value;
            _toText = Iso(value);
        }
    }

    public string? Account { get; init; }

    public string? Flow { get; init; }

    public string? Category { get; init; }

    public string? Group { get; init; }

    public string? Merchant { get; init; }

    public string? Text { get; init; }

    public static ReportFilter Empty { get; } = new();

    public bool IsActive
        => _fromText is not null
           || _toText is not null
           || Account is not null
           || Flow is not null
           || Category is not null
           || Group is not null
           || Merchant is not null
           || !string.IsNullOrWhiteSpace(Text);

    public static string? Iso(DateOnly? date)
        => date?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    public bool Matches(StoredTransaction row)
    {
        if (_fromText is not null && string.CompareOrdinal(row.Date, _fromText) < 0)
        {
            return false;
        }

        if (_toText is not null && string.CompareOrdinal(row.Date, _toText) > 0)
        {
            return false;
        }

        if (Account is not null && !string.Equals(row.Account, Account, StringComparison.Ordinal))
        {
            return false;
        }

        if (Flow is not null && !string.Equals(row.Flow, Flow, StringComparison.Ordinal))
        {
            return false;
        }

        if (Category is not null && !string.Equals(row.Category, Category, StringComparison.Ordinal))
        {
            return false;
        }

        if (Group is not null && !string.Equals(row.CategoryGroup, Group, StringComparison.Ordinal))
        {
            return false;
        }

        if (Merchant is not null && !string.Equals(row.Merchant, Merchant, StringComparison.Ordinal))
        {
            return false;
        }

        if (!string.IsNullOrWhiteSpace(Text) && !ContainsText(row, Text))
        {
            return false;
        }

        return true;
    }

    public List<StoredTransaction> Apply(IReadOnlyList<StoredTransaction> rows)
    {
        var result = new List<StoredTransaction>(rows.Count);
        foreach (var row in rows)
        {
            if (Matches(row))
            {
                result.Add(row);
            }
        }

        return result;
    }

    /// <summary>The filter as one line for the status strip.</summary>
    public string Describe()
    {
        if (!IsActive)
        {
            return "لا توجد مرشحات";
        }

        var parts = new List<string>();
        if (_fromText is not null && _toText is not null) parts.Add($"{_fromText} → {_toText}");
        else if (_fromText is not null) parts.Add($"من {_fromText}");
        else if (_toText is not null) parts.Add($"إلى {_toText}");

        if (Account is not null) parts.Add($"حساب {Account}");
        if (Flow is not null) parts.Add(FlowLabels.Name(Flow));
        if (Category is not null) parts.Add($"فئة {Category}");
        if (Group is not null) parts.Add($"مجموعة {Group}");
        if (Merchant is not null) parts.Add($"تاجر {Merchant}");
        if (!string.IsNullOrWhiteSpace(Text)) parts.Add($"\"{Text}\"");

        return string.Join(" · ", parts);
    }

    private static bool ContainsText(StoredTransaction row, string text)
        => row.Description.Contains(text, StringComparison.OrdinalIgnoreCase)
           || row.Note.Contains(text, StringComparison.OrdinalIgnoreCase)
           || row.Type.Contains(text, StringComparison.OrdinalIgnoreCase)
           || row.Merchant.Contains(text, StringComparison.OrdinalIgnoreCase);
}

/// <summary>The Arabic label a flow is shown under, matching the PDF report.</summary>
public static class FlowLabels
{
    public static string Name(string flow) => flow switch
    {
        Flows.Expense => "مصروف",
        Flows.Income => "دخل",
        Flows.Transfer => "تحويل",
        Flows.Savings => "ادخار",
        Flows.Refund => "استرداد",
        Flows.Fee => "رسوم",
        Flows.Cash => "نقد",
        Flows.Uncategorized => "غير مصنّف",
        _ => flow,
    };
}

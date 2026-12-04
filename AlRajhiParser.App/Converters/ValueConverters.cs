using System.Globalization;
using System.Windows;
using System.Windows.Data;

namespace AlRajhiParser.App.Converters;

/// <summary>
/// Money and counts, always with <see cref="CultureInfo.InvariantCulture"/>: the machine's culture must
/// never decide where a thousands separator goes or which glyph a minus sign is.
/// </summary>
public sealed class MoneyConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        var format = parameter as string ?? "N2";

        return value switch
        {
            decimal amount => amount.ToString(format, CultureInfo.InvariantCulture),
            double amount => ((decimal)amount).ToString(format, CultureInfo.InvariantCulture),
            int count => count.ToString(format, CultureInfo.InvariantCulture),
            long count => count.ToString(format, CultureInfo.InvariantCulture),
            _ => string.Empty,
        };
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
        => throw new NotSupportedException();
}

/// <summary>A share of a whole, one decimal place, invariant culture.</summary>
public sealed class PercentConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
        => value is decimal share ? $"{share:0.0}%" : string.Empty;

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
        => throw new NotSupportedException();
}

/// <summary>Turns a bool into <see cref="Visibility"/>, optionally inverted.</summary>
public sealed class BoolToVisibilityConverter : IValueConverter
{
    public bool Invert { get; set; }

    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        var flag = value is true;
        if (Invert) flag = !flag;
        return flag ? Visibility.Visible : Visibility.Collapsed;
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
        => throw new NotSupportedException();
}

/// <summary>Nothing (or an empty string) hides the element; anything else shows it.</summary>
public sealed class EmptyToVisibilityConverter : IValueConverter
{
    public bool Invert { get; set; }

    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        var empty = value is null || (value is string text && string.IsNullOrWhiteSpace(text));
        if (Invert) empty = !empty;
        return empty ? Visibility.Collapsed : Visibility.Visible;
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
        => throw new NotSupportedException();
}

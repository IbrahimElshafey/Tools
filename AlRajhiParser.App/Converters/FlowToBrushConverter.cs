using System.Globalization;
using System.Windows.Data;
using System.Windows.Media;
using AlRajhiParser.Core;
using AlRajhiParser.Core.Classification;

namespace AlRajhiParser.App.Converters;

/// <summary>The colour a flow is drawn in, shared by the badges, the tables and the charts.</summary>
public sealed class FlowToBrushConverter : IValueConverter
{
    private static readonly SolidColorBrush Expense = Frozen(0xD9, 0x53, 0x4F);
    private static readonly SolidColorBrush Income = Frozen(0x1E, 0x84, 0x49);
    private static readonly SolidColorBrush Transfer = Frozen(0x0B, 0x5F, 0x8A);
    private static readonly SolidColorBrush Savings = Frozen(0x16, 0xA0, 0x85);
    private static readonly SolidColorBrush Refund = Frozen(0x9B, 0x59, 0xB6);
    private static readonly SolidColorBrush Fee = Frozen(0xE6, 0x7E, 0x22);
    private static readonly SolidColorBrush Cash = Frozen(0x7F, 0x8C, 0x8D);
    private static readonly SolidColorBrush Uncategorized = Frozen(0xF3, 0x9C, 0x12);

    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
        => (value as string) switch
        {
            Flows.Expense => Expense,
            Flows.Income => Income,
            Flows.Transfer => Transfer,
            Flows.Savings => Savings,
            Flows.Refund => Refund,
            Flows.Fee => Fee,
            Flows.Cash => Cash,
            Flows.Uncategorized => Uncategorized,
            _ => Cash,
        };

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
        => throw new NotSupportedException();

    private static SolidColorBrush Frozen(byte red, byte green, byte blue)
    {
        var brush = new SolidColorBrush(Color.FromRgb(red, green, blue));
        brush.Freeze();
        return brush;
    }
}

/// <summary>A warning's severity as a colour: red for an error, amber for a warning, grey for a note.</summary>
public sealed class SeverityToBrushConverter : IValueConverter
{
    private static readonly SolidColorBrush Info = Frozen(0x6B, 0x77, 0x85);
    private static readonly SolidColorBrush Warning = Frozen(0xC7, 0x7C, 0x02);
    private static readonly SolidColorBrush Error = Frozen(0xD9, 0x53, 0x4F);

    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
        => value switch
        {
            WarningSeverity.Error => Error,
            WarningSeverity.Warning => Warning,
            _ => Info,
        };

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
        => throw new NotSupportedException();

    private static SolidColorBrush Frozen(byte red, byte green, byte blue)
    {
        var brush = new SolidColorBrush(Color.FromRgb(red, green, blue));
        brush.Freeze();
        return brush;
    }
}

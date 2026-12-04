using System.Globalization;
using OxyPlot;
using OxyPlot.Axes;
using OxyPlot.Legends;
using OxyPlot.Series;

namespace AlRajhiParser.App.Charts;

/// <summary>One labelled figure a chart draws.</summary>
public sealed record ChartSlice(string Label, decimal Value);

/// <summary>A label with the money that went out and the money that came back.</summary>
public sealed record ChartPair(string Label, decimal Paid, decimal Back);

/// <summary>The two axes of the monthly heat map, kept on the series so a click can name its cell.</summary>
public sealed record ChartGrid(IReadOnlyList<string> Columns, IReadOnlyList<string> Rows);

/// <summary>What the user picked in a chart: the label, and the second dimension for a heat map cell.</summary>
public sealed record ChartSelection(string Label, string? Detail = null);

/// <summary>
/// Every chart the report pages draw. The colours are the ones the PDF report is painted with, so a
/// category keeps its colour from the window to the printed page. Charts only ever draw figures the
/// <c>ReportModel</c> already computed; nothing here aggregates.
/// </summary>
public static class ChartFactory
{
    /// <summary>The slice that stands for everything too small to name.</summary>
    public const string OtherLabel = "أخرى";

    private static readonly OxyColor Ink = OxyColor.FromRgb(0x1F, 0x2A, 0x37);
    private static readonly OxyColor Muted = OxyColor.FromRgb(0x6B, 0x77, 0x85);
    private static readonly OxyColor Accent = OxyColor.FromRgb(0x0B, 0x5F, 0x8A);
    private static readonly OxyColor Soft = OxyColor.FromRgb(0xE8, 0xEF, 0xF7);
    private static readonly OxyColor LineColor = OxyColor.FromRgb(0xD6, 0xDF, 0xEA);
    private static readonly OxyColor Other = OxyColor.FromRgb(0x7F, 0x8C, 0x8D);

    private static readonly OxyColor[] Colors =
    [
        OxyColor.FromRgb(0x0B, 0x5F, 0x8A),
        OxyColor.FromRgb(0xD9, 0x53, 0x4F),
        OxyColor.FromRgb(0x5C, 0xB8, 0x5C),
        OxyColor.FromRgb(0xF0, 0xAD, 0x4E),
        OxyColor.FromRgb(0x5B, 0xC0, 0xDE),
        OxyColor.FromRgb(0x9B, 0x59, 0xB6),
        OxyColor.FromRgb(0x16, 0xA0, 0x85),
        OxyColor.FromRgb(0xE6, 0x7E, 0x22),
        OxyColor.FromRgb(0x34, 0x49, 0x5E),
        OxyColor.FromRgb(0xC0, 0x39, 0x2B),
        OxyColor.FromRgb(0x27, 0xAE, 0x60),
        OxyColor.FromRgb(0x8E, 0x44, 0xAD),
        OxyColor.FromRgb(0x29, 0x80, 0xB9),
        OxyColor.FromRgb(0xD3, 0x54, 0x00),
        OxyColor.FromRgb(0x7F, 0x8C, 0x8D),
        OxyColor.FromRgb(0xF3, 0x9C, 0x12),
    ];

    public static OxyColor ColorAt(int index) => Colors[Math.Abs(index) % Colors.Length];

    /// <summary>The biggest <paramref name="count"/> figures, with the rest summed into one slice.</summary>
    public static List<ChartSlice> Top(IReadOnlyList<ChartSlice> slices, int count)
    {
        ArgumentNullException.ThrowIfNull(slices);

        var ordered = new List<ChartSlice>(slices);
        ordered.Sort(static (left, right) => right.Value.CompareTo(left.Value));
        if (ordered.Count <= count)
        {
            return ordered;
        }

        var kept = ordered.GetRange(0, count);
        var rest = 0m;
        for (var index = count; index < ordered.Count; index++)
        {
            rest += ordered[index].Value;
        }

        if (rest > 0)
        {
            kept.Add(new ChartSlice(OtherLabel, rest));
        }

        return kept;
    }

    /// <summary>A share-of-the-whole pie.</summary>
    public static PlotModel Pie(IReadOnlyList<ChartSlice> slices)
    {
        ArgumentNullException.ThrowIfNull(slices);

        var model = Create();
        var series = new PieSeries
        {
            Stroke = OxyColors.White,
            StrokeThickness = 1,
            AngleSpan = 360,
            StartAngle = 0,
            Diameter = 0.85,
            InsideLabelFormat = null,
            OutsideLabelFormat = "{2:0}%",
            TickDistance = 6,
            TextColor = Ink,
            FontSize = 10,
            TrackerFormatString = "{0}\n{1}: {2:N0}",
        };

        for (var index = 0; index < slices.Count; index++)
        {
            var slice = slices[index];
            series.Slices.Add(new PieSlice(slice.Label, (double)slice.Value)
            {
                Fill = slice.Label == OtherLabel ? Other : ColorAt(index),
            });
        }

        model.Series.Add(series);
        return model;
    }

    /// <summary>Horizontal bars: one bar per label, biggest at the top.</summary>
    public static PlotModel Bars(IReadOnlyList<ChartSlice> items)
    {
        ArgumentNullException.ThrowIfNull(items);

        var model = Create();
        var labels = Labels(items);

        model.Axes.Add(CategoryAxisFor(AxisPosition.Left, labels, gapWidth: 0.4));

        model.Axes.Add(ValueAxis(AxisPosition.Bottom));

        var series = new BarSeries
        {
            StrokeThickness = 0,
            LabelPlacement = LabelPlacement.Outside,
            LabelFormatString = "{0:N0}",
            TextColor = Muted,
            FontSize = 9,
            Tag = labels,
            TrackerFormatString = "{1}: {2:N0}",
        };

        for (var index = 0; index < items.Count; index++)
        {
            series.Items.Add(new BarItem { Value = (double)items[index].Value, Color = ColorAt(index) });
        }

        model.Series.Add(series);
        return model;
    }

    /// <summary>
    /// Vertical columns, for a run of months where the order carries the meaning. A BarSeries only draws
    /// horizontal bars (it demands a category axis on Y), so the columns are rectangles that each carry
    /// their own colour.
    /// </summary>
    public static PlotModel Columns(IReadOnlyList<ChartSlice> items)
    {
        ArgumentNullException.ThrowIfNull(items);

        var model = Create();
        var labels = Labels(items);

        model.Axes.Add(CategoryAxisFor(AxisPosition.Bottom, labels, gapWidth: 0.4, angle: items.Count > 8 ? -40 : 0, fontSize: 9));

        model.Axes.Add(ValueAxis(AxisPosition.Left));

        var series = new RectangleBarSeries
        {
            StrokeThickness = 0,
            Tag = labels,
            TrackerFormatString = "{0}\n{6:N0}",
        };

        for (var index = 0; index < items.Count; index++)
        {
            series.Items.Add(new RectangleBarItem
            {
                X0 = index - 0.3,
                X1 = index + 0.3,
                Y0 = 0,
                Y1 = (double)items[index].Value,
                Color = ColorAt(index),
                Title = items[index].Label,
            });
        }

        model.Series.Add(series);
        return model;
    }

    /// <summary>A running total drawn as a line, for the savings that accumulated.</summary>
    public static PlotModel Line(IReadOnlyList<ChartSlice> items)
    {
        ArgumentNullException.ThrowIfNull(items);

        var model = Create();
        var labels = Labels(items);

        model.Axes.Add(new LinearAxis
        {
            Position = AxisPosition.Bottom,
            Minimum = -0.5,
            Maximum = items.Count - 0.5,
            MajorStep = 1,
            MinorStep = 1,
            LabelFormatter = value => LabelAt(labels, value),
            TextColor = Ink,
            FontSize = 9,
            TicklineColor = LineColor,
            AxislineStyle = LineStyle.None,
            TickStyle = TickStyle.None,
            IsZoomEnabled = false,
            IsPanEnabled = false,
        });

        model.Axes.Add(ValueAxis(AxisPosition.Left));

        var series = new LineSeries
        {
            Color = Accent,
            StrokeThickness = 2,
            MarkerType = MarkerType.Circle,
            MarkerSize = 3,
            MarkerFill = Accent,
            Tag = labels,
            TrackerFormatString = "{1}: {2:N0}",
        };

        for (var index = 0; index < items.Count; index++)
        {
            series.Points.Add(new DataPoint(index, (double)items[index].Value));
        }

        model.Series.Add(series);
        return model;
    }

    /// <summary>
    /// Money out and money back, side by side, for the refund pairs. Grouped bars are drawn along the
    /// category axis, so the groups run down the left and the money runs along the bottom.
    /// </summary>
    public static PlotModel Paired(IReadOnlyList<ChartPair> items)
    {
        ArgumentNullException.ThrowIfNull(items);

        var model = Create();
        AddLegend(model);
        var labels = Labels(items.Select(item => new ChartSlice(item.Label, item.Paid)).ToList());

        model.Axes.Add(CategoryAxisFor(AxisPosition.Left, labels, gapWidth: 0.3, fontSize: 9));

        model.Axes.Add(ValueAxis(AxisPosition.Bottom));

        var paid = new BarSeries
        {
            Title = "مدفوع",
            FillColor = OxyColor.FromRgb(0xD9, 0x53, 0x4F),
            StrokeThickness = 0,
            Tag = labels,
            TrackerFormatString = "{1}: {2:N0}",
        };

        var back = new BarSeries
        {
            Title = "مسترد",
            FillColor = OxyColor.FromRgb(0x1E, 0x84, 0x49),
            StrokeThickness = 0,
            Tag = labels,
            TrackerFormatString = "{1}: {2:N0}",
        };

        foreach (var item in items)
        {
            paid.Items.Add(new BarItem { Value = (double)item.Paid });
            back.Items.Add(new BarItem { Value = (double)item.Back });
        }

        model.Series.Add(paid);
        model.Series.Add(back);
        return model;
    }

    /// <summary>Months across, groups down, spending in the colour of each cell.</summary>
    public static PlotModel HeatMap(ChartGrid grid, decimal[,] values)
    {
        ArgumentNullException.ThrowIfNull(grid);
        ArgumentNullException.ThrowIfNull(values);

        var model = Create();
        var maximum = 0m;
        foreach (var value in values)
        {
            if (value > maximum)
            {
                maximum = value;
            }
        }

        var colorAxis = new LinearColorAxis
        {
            Position = AxisPosition.Right,
            Key = "spending",
            Palette = HeatPalette(),
            Minimum = 0,
            Maximum = maximum > 0 ? (double)maximum : 1,
            InvalidNumberColor = Soft,
            TextColor = Muted,
            FontSize = 9,
            IsZoomEnabled = false,
            IsPanEnabled = false,
        };

        model.Axes.Add(colorAxis);
        model.Axes.Add(CategoryAxisFor(AxisPosition.Bottom, grid.Columns, angle: -40, fontSize: 9));

        model.Axes.Add(CategoryAxisFor(AxisPosition.Left, grid.Rows, fontSize: 9));

        var data = new double[grid.Columns.Count, grid.Rows.Count];
        for (var column = 0; column < grid.Columns.Count; column++)
        {
            for (var row = 0; row < grid.Rows.Count; row++)
            {
                data[column, row] = (double)values[column, row];
            }
        }

        model.Series.Add(new HeatMapSeries
        {
            X0 = 0,
            X1 = grid.Columns.Count - 1,
            Y0 = 0,
            Y1 = grid.Rows.Count - 1,
            CoordinateDefinition = HeatMapCoordinateDefinition.Center,
            RenderMethod = HeatMapRenderMethod.Rectangles,
            Data = data,
            ColorAxisKey = "spending",
            LabelFormatString = "{0:N0}",
            FontSize = 8,
            Tag = grid,
        });

        return model;
    }

    /// <summary>
    /// A category axis with its labels attached. CategoryAxis.Labels is read-only, so the labels are added
    /// rather than assigned.
    /// </summary>
    private static CategoryAxis CategoryAxisFor(
        AxisPosition position,
        IReadOnlyList<string> labels,
        double gapWidth = 0,
        double angle = 0,
        double fontSize = 10)
    {
        var axis = new CategoryAxis
        {
            Position = position,
            GapWidth = gapWidth,
            Angle = angle,
            TextColor = Ink,
            FontSize = fontSize,
            TicklineColor = LineColor,
            AxislineStyle = LineStyle.None,
            TickStyle = TickStyle.None,
        };

        axis.Labels.AddRange(labels);
        return axis;
    }

    private static PlotModel Create() => new()
    {
        Background = OxyColors.Transparent,
        PlotAreaBorderColor = LineColor,
        TextColor = Ink,
        DefaultFont = "Segoe UI",
        DefaultFontSize = 11,
        Culture = CultureInfo.InvariantCulture,
        IsLegendVisible = false,
    };

    private static LinearAxis ValueAxis(AxisPosition position) => new()
    {
        Position = position,
        MinimumPadding = 0,
        MaximumPadding = 0.1,
        AbsoluteMinimum = 0,
        MajorGridlineStyle = LineStyle.Solid,
        MajorGridlineColor = Soft,
        MinorGridlineStyle = LineStyle.None,
        TicklineColor = LineColor,
        AxislineStyle = LineStyle.None,
        TickStyle = TickStyle.None,
        TextColor = Muted,
        FontSize = 9,
        StringFormat = "N0",
        IsZoomEnabled = false,
        IsPanEnabled = false,
    };

    private static void AddLegend(PlotModel model)
    {
        model.IsLegendVisible = true;
        model.Legends.Add(new Legend
        {
            LegendPosition = LegendPosition.TopRight,
            LegendPlacement = LegendPlacement.Outside,
            LegendOrientation = LegendOrientation.Horizontal,
            LegendFontSize = 10,
            LegendTextColor = Ink,
            LegendBorderThickness = 0,
            LegendBackground = OxyColors.Transparent,
        });
    }

    private static OxyPalette HeatPalette()
    {
        var colors = new OxyColor[32];
        for (var index = 0; index < colors.Length; index++)
        {
            colors[index] = OxyColor.Interpolate(Soft, Accent, index / (double)(colors.Length - 1));
        }

        return new OxyPalette(colors);
    }

    private static string[] Labels(IReadOnlyList<ChartSlice> items)
    {
        var labels = new string[items.Count];
        for (var index = 0; index < items.Count; index++)
        {
            labels[index] = items[index].Label;
        }

        return labels;
    }

    private static string LabelAt(string[] labels, double value)
    {
        var index = (int)Math.Round(value, MidpointRounding.AwayFromZero);
        return index >= 0 && index < labels.Length ? labels[index] : string.Empty;
    }
}

using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using AlRajhiParser.App.Charts;
using OxyPlot;
using OxyPlot.Series;
using OxyPlot.Wpf;

namespace AlRajhiParser.App.Controls;

/// <summary>
/// Draws one <see cref="PlotModel"/> and turns a click on a slice, a bar or a heatmap cell into a
/// <see cref="ChartSelection"/>. The selection is handed to <see cref="SelectionCommand"/>, so the page
/// decides what a click means and this control never knows about filters.
/// </summary>
public partial class ChartHost : UserControl
{
    /// <summary>How far from a shape a click still counts, in device-independent pixels.</summary>
    private const double HitTolerance = 14;

    public static readonly DependencyProperty ModelProperty = DependencyProperty.Register(
        nameof(Model),
        typeof(PlotModel),
        typeof(ChartHost),
        new PropertyMetadata(null, OnModelChanged));

    public static readonly DependencyProperty SelectionCommandProperty = DependencyProperty.Register(
        nameof(SelectionCommand),
        typeof(ICommand),
        typeof(ChartHost),
        new PropertyMetadata(null));

    public ChartHost()
    {
        InitializeComponent();
        View.PreviewMouseLeftButtonDown += OnPreviewMouseLeftButtonDown;
    }

    /// <summary>The chart to draw, or <c>null</c> when the page has nothing to show.</summary>
    public PlotModel? Model
    {
        get => (PlotModel?)GetValue(ModelProperty);
        set => SetValue(ModelProperty, value);
    }

    /// <summary>Invoked with a <see cref="ChartSelection"/> when the user clicks a shape.</summary>
    public ICommand? SelectionCommand
    {
        get => (ICommand?)GetValue(SelectionCommandProperty);
        set => SetValue(SelectionCommandProperty, value);
    }

    private static void OnModelChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        var host = (ChartHost)d;
        host.View.Model = e.NewValue as PlotModel;
        host.Placeholder.Visibility = e.NewValue is null ? Visibility.Visible : Visibility.Collapsed;
    }

    private void OnPreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (View.ActualModel is not { } model || SelectionCommand is not { } command)
        {
            return;
        }

        var position = e.GetPosition(View);
        var selection = Resolve(model, new ScreenPoint(position.X, position.Y));
        if (selection is null || !command.CanExecute(selection))
        {
            return;
        }

        command.Execute(selection);
        e.Handled = true;
    }

    /// <summary>What the click landed on, or <c>null</c> when it landed on nothing that means anything.</summary>
    private static ChartSelection? Resolve(PlotModel model, ScreenPoint point)
    {
        if (model.GetSeriesFromPoint(point, HitTolerance) is not { } series)
        {
            return null;
        }

        return series switch
        {
            PieSeries pie => FromPie(pie, point),
            HeatMapSeries heat => FromHeatMap(heat, point),
            _ => FromLabel(series, point),
        };
    }

    private static ChartSelection? FromPie(PieSeries series, ScreenPoint point)
    {
        var hit = series.GetNearestPoint(point, false);
        if (hit?.Item is PieSlice slice)
        {
            return new ChartSelection(slice.Label);
        }

        var index = Index(hit);
        return index >= 0 && index < series.Slices.Count
            ? new ChartSelection(series.Slices[index].Label)
            : null;
    }

    private static ChartSelection? FromHeatMap(HeatMapSeries series, ScreenPoint point)
    {
        if (series.Tag is not ChartGrid grid)
        {
            return null;
        }

        var hit = series.GetNearestPoint(point, false);
        if (hit is null)
        {
            return null;
        }

        var column = (int)Math.Round(hit.DataPoint.X, MidpointRounding.AwayFromZero);
        var row = (int)Math.Round(hit.DataPoint.Y, MidpointRounding.AwayFromZero);
        if (column < 0 || column >= grid.Columns.Count || row < 0 || row >= grid.Rows.Count)
        {
            return null;
        }

        // The label is the month, the detail is the group: the page drills into that cell's month and group.
        return new ChartSelection(grid.Columns[column], grid.Rows[row]);
    }

    private static ChartSelection? FromLabel(Series series, ScreenPoint point)
    {
        if (series.Tag is not string[] labels)
        {
            return null;
        }

        var hit = series.GetNearestPoint(point, false);
        if (hit is null)
        {
            return null;
        }

        var index = (int)Math.Round(hit.DataPoint.X, MidpointRounding.AwayFromZero);
        if (index < 0 || index >= labels.Length)
        {
            index = Index(hit);
        }

        return index >= 0 && index < labels.Length ? new ChartSelection(labels[index]) : null;
    }

    private static int Index(TrackerHitResult? hit)
        => hit is null ? -1 : (int)Math.Round(hit.Index, MidpointRounding.AwayFromZero);
}

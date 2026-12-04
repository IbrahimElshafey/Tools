using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Media;
using System.Windows.Threading;
using AlRajhiParser.App.Controls;

namespace AlRajhiParser.Tests;

/// <summary>
/// Guards the rich grid's spreadsheet behaviour: the search box looks through every column, each header
/// carries its own filter, clearing restores every row, and the page's selection stays in step.
/// </summary>
[TestClass]
public sealed class RichDataGridSmokeTests
{
    /// <summary>Runs the whole check on one STA thread, because WPF controls need one.</summary>
    [TestMethod]
    public void SearchFilterAndClearBehaveLikeASpreadsheet()
    {
        Exception? failure = null;

        var thread = new Thread(() =>
        {
            try
            {
                Run();
            }
            catch (Exception ex)
            {
                failure = ex;
            }
        });

        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();

        Assert.IsNull(failure, failure?.ToString());
    }

    private static void Run()
    {
        if (Application.Current is null)
        {
            var app = new Application();
            app.Resources.MergedDictionaries.Add(new ResourceDictionary
            {
                Source = new Uri("pack://application:,,,/AlRajhiParser.App;component/Themes/Styles.xaml"),
            });
            app.Resources.MergedDictionaries.Add(new ResourceDictionary
            {
                Source = new Uri("pack://application:,,,/AlRajhiParser.App;component/Converters/Converters.xaml"),
            });
        }

        var rows = new ObservableCollection<SampleRow>
        {
            new("alpha", "one"),
            new("beta", "two"),
            new("gamma", "three"),
        };

        var control = new RichDataGrid();
        control.Columns.Add(new DataGridTextColumn { Header = "Name", Binding = new Binding(nameof(SampleRow.Name)) });
        control.Columns.Add(new DataGridTextColumn { Header = "Note", Binding = new Binding(nameof(SampleRow.Note)) });
        control.ItemsSource = rows;
        control.SelectedItem = rows[1];

        var window = new Window
        {
            Width = 700,
            Height = 400,
            ShowInTaskbar = false,
            Content = control,
        };

        window.Show();
        Pump();

        var grid = Find<DataGrid>(control);
        var search = (TextBox)control.FindName("SearchBox")!;
        var clear = (Button)control.FindName("ClearButton")!;
        var count = (TextBlock)control.FindName("CountText")!;

        Assert.AreEqual(2, grid.Columns.Count, "columns pass through to the inner grid");
        Assert.IsInstanceOfType<StackPanel>(grid.Columns[0].Header, "header carries a filter box");
        Assert.AreEqual(3, grid.Items.Count);
        Assert.AreSame(rows[1], grid.SelectedItem, "the page selection reaches the grid");

        search.Text = "gam";
        Pump();
        Assert.AreEqual(1, grid.Items.Count, "search narrows every column");
        Assert.IsTrue(count.Text.Contains('1'), $"the count says what is left, was '{count.Text}'");

        clear.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        Pump();
        Assert.AreEqual(3, grid.Items.Count, "clear shows every row again");
        Assert.AreEqual(string.Empty, search.Text, "clear empties the search box");

        var columnFilter = ((StackPanel)grid.Columns[1].Header).Children.OfType<TextBox>().Single();
        columnFilter.Text = "two";
        Pump();
        Assert.AreEqual(1, grid.Items.Count, "a column filter narrows that column");

        clear.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        Pump();
        Assert.AreEqual(3, grid.Items.Count);

        search.Text = "alpha";
        Pump();
        Assert.AreEqual(1, grid.Items.Count, "the search box still works after clear");

        window.Close();
        Pump();
    }

    private static void Pump()
    {
        var frame = new DispatcherFrame();
        Dispatcher.CurrentDispatcher.BeginInvoke(
            DispatcherPriority.ApplicationIdle,
            new Action(() => frame.Continue = false));
        Dispatcher.PushFrame(frame);
    }

    private static T Find<T>(DependencyObject root)
        where T : DependencyObject
    {
        if (root is T match)
        {
            return match;
        }

        var children = VisualTreeHelper.GetChildrenCount(root);
        for (var index = 0; index < children; index++)
        {
            var found = FindOrDefault<T>(VisualTreeHelper.GetChild(root, index));
            if (found is not null)
            {
                return found;
            }
        }

        throw new InvalidOperationException($"{typeof(T).Name} was not found in the tree.");
    }

    private static T? FindOrDefault<T>(DependencyObject root)
        where T : DependencyObject
    {
        if (root is T match)
        {
            return match;
        }

        var children = VisualTreeHelper.GetChildrenCount(root);
        for (var index = 0; index < children; index++)
        {
            var found = FindOrDefault<T>(VisualTreeHelper.GetChild(root, index));
            if (found is not null)
            {
                return found;
            }
        }

        return null;
    }

    private sealed record SampleRow(string Name, string Note);
}

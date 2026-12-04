using System.ComponentModel;
using System.Windows;
using AlRajhiParser.App.Services;
using AlRajhiParser.App.ViewModels;

namespace AlRajhiParser.App.Views;

/// <summary>
/// The window itself. It only restores and remembers where it was: everything else it shows is the
/// <see cref="ShellViewModel"/>'s, so the layout carries no state of its own.
/// </summary>
public partial class ShellWindow : Window
{
    public ShellWindow()
    {
        InitializeComponent();
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);

        if (DataContext is not ShellViewModel shell)
        {
            return;
        }

        var bounds = shell.SavedWindowBounds;
        if (bounds.Width > 200 && bounds.Height > 200)
        {
            Width = bounds.Width;
            Height = bounds.Height;
        }

        if (!double.IsNaN(bounds.Left) && !double.IsNaN(bounds.Top))
        {
            WindowStartupLocation = WindowStartupLocation.Manual;
            Left = bounds.Left;
            Top = bounds.Top;
        }

        WindowState = bounds.ToWindowState();
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        if (DataContext is ShellViewModel shell)
        {
            var restore = RestoreBounds;
            shell.RememberWindowBounds(new WindowBounds
            {
                Left = WindowState == WindowState.Normal ? Left : restore.Left,
                Top = WindowState == WindowState.Normal ? Top : restore.Top,
                Width = restore.Width > 200 ? restore.Width : Width,
                Height = restore.Height > 200 ? restore.Height : Height,
                State = WindowState.ToString(),
            });
        }

        base.OnClosing(e);
    }
}

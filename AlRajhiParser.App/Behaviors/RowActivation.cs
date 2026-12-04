using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace AlRajhiParser.App.Behaviors;

/// <summary>
/// Runs a command when a row is double-clicked. A grid cannot bind a command the way a button can, and
/// this keeps the handler in one place instead of a code-behind file per page.
/// </summary>
public static class RowActivation
{
    public static readonly DependencyProperty CommandProperty = DependencyProperty.RegisterAttached(
        "Command",
        typeof(ICommand),
        typeof(RowActivation),
        new PropertyMetadata(null, OnCommandChanged));

    public static void SetCommand(DependencyObject element, ICommand? value)
        => element.SetValue(CommandProperty, value);

    public static ICommand? GetCommand(DependencyObject element)
        => (ICommand?)element.GetValue(CommandProperty);

    private static void OnCommandChanged(DependencyObject element, DependencyPropertyChangedEventArgs e)
    {
        if (element is not Control control)
        {
            return;
        }

        control.MouseDoubleClick -= OnMouseDoubleClick;
        if (e.NewValue is ICommand)
        {
            control.MouseDoubleClick += OnMouseDoubleClick;
        }
    }

    private static void OnMouseDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (sender is not DependencyObject element || GetCommand(element) is not { } command)
        {
            return;
        }

        if (!command.CanExecute(null))
        {
            return;
        }

        command.Execute(null);
        e.Handled = true;
    }
}

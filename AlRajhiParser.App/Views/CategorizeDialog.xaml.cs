using System.Windows;
using AlRajhiParser.App.Services;
using AlRajhiParser.Core;

namespace AlRajhiParser.App.Views;

/// <summary>
/// Asks which category a merchant belongs to: the row the user picked, the text a new rule should match,
/// and the category to file it under.
/// </summary>
public partial class CategorizeDialog : Window
{
    public CategorizeDialog(string detail, string suggestedPattern, IReadOnlyList<CategoryDefinition> options)
    {
        ArgumentNullException.ThrowIfNull(options);

        InitializeComponent();
        DetailText.Text = detail;
        PatternBox.Text = suggestedPattern;
        CategoryBox.ItemsSource = options;
        CategoryBox.SelectedIndex = options.Count > 0 ? 0 : -1;
        Loaded += OnLoaded;
    }

    /// <summary>What the user picked; set only when the dialog is accepted.</summary>
    public CategoryPick? Pick { get; private set; }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        PatternBox.Focus();
        PatternBox.SelectAll();
    }

    private void OnSave(object sender, RoutedEventArgs e)
    {
        var pattern = PatternBox.Text.Trim();
        if (pattern.Length == 0)
        {
            Fail("اكتب نصاً تطابقه القاعدة.");
            return;
        }

        if (CategoryBox.SelectedItem is not CategoryDefinition category)
        {
            Fail("اختر تصنيفاً.");
            return;
        }

        Pick = new CategoryPick(category.Name, pattern);
        DialogResult = true;
    }

    private void OnCancel(object sender, RoutedEventArgs e) => DialogResult = false;

    private void Fail(string message)
    {
        ErrorText.Text = message;
        ErrorText.Visibility = Visibility.Visible;
    }
}

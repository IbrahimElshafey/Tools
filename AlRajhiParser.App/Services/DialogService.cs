using System.IO;
using System.Windows;
using AlRajhiParser.App.Views;
using AlRajhiParser.Core;

namespace AlRajhiParser.App.Services;

/// <summary>What the user picked in the category prompt.</summary>
/// <param name="Category">The category the merchant belongs to.</param>
/// <param name="Pattern">The text a new rule should match, trimmed.</param>
public sealed record CategoryPick(string Category, string Pattern);

/// <summary>The dialogs the view models need, kept behind an interface so they can be faked.</summary>
public interface IDialogService
{
    IReadOnlyList<string> PickPdfFiles(string? startFolder);

    string? PickFolder(string? startFolder);

    string? PickDatabase(string? startFolder);

    string? PickCategoryFile(string? startFolder);

    string? PickSaveFile(string suggestedPath, string filter);

    /// <summary>
    /// Asks which category a merchant belongs to, showing <paramref name="detail"/> above a text box and a
    /// category drop-down. Returns <c>null</c> when the user cancels.
    /// </summary>
    CategoryPick? PickCategory(string detail, string suggestedPattern, IReadOnlyList<CategoryDefinition> options);

    void ShowMessage(string title, string message);

    bool Confirm(string title, string message);
}

/// <summary>The real thing: <see cref="Microsoft.Win32.OpenFileDialog"/> and <see cref="MessageBox"/>.</summary>
public sealed class DialogService : IDialogService
{
    private const string PdfFilter = "ملفات PDF (*.pdf)|*.pdf|كل الملفات (*.*)|*.*";
    private const string DatabaseFilter = "قواعد بيانات SQLite (*.db)|*.db|كل الملفات (*.*)|*.*";
    private const string CategoryFilter = "قواعد التصنيف (*.json)|*.json|كل الملفات (*.*)|*.*";

    public IReadOnlyList<string> PickPdfFiles(string? startFolder)
    {
        var dialog = new Microsoft.Win32.OpenFileDialog
        {
            Title = "إضافة كشوف حساب",
            Filter = PdfFilter,
            Multiselect = true,
            CheckFileExists = true,
        };

        ApplyStartFolder(dialog, startFolder);
        return dialog.ShowDialog() == true ? dialog.FileNames : [];
    }

    public string? PickFolder(string? startFolder)
    {
        var dialog = new Microsoft.Win32.OpenFolderDialog { Title = "اختر مجلد كشوف الحساب" };
        ApplyStartFolder(dialog, startFolder);
        return dialog.ShowDialog() == true ? dialog.FolderName : null;
    }

    public string? PickDatabase(string? startFolder)
    {
        var dialog = new Microsoft.Win32.OpenFileDialog
        {
            Title = "فتح قاعدة بيانات",
            Filter = DatabaseFilter,
            CheckFileExists = true,
        };

        ApplyStartFolder(dialog, startFolder);
        return dialog.ShowDialog() == true ? dialog.FileName : null;
    }

    public string? PickCategoryFile(string? startFolder)
    {
        var dialog = new Microsoft.Win32.OpenFileDialog
        {
            Title = "اختر قواعد التصنيف",
            Filter = CategoryFilter,
            CheckFileExists = true,
        };

        ApplyStartFolder(dialog, startFolder);
        return dialog.ShowDialog() == true ? dialog.FileName : null;
    }

    public string? PickSaveFile(string suggestedPath, string filter)
    {
        var dialog = new Microsoft.Win32.SaveFileDialog
        {
            Title = "حفظ التقرير",
            Filter = filter,
            FileName = Path.GetFileName(suggestedPath),
            OverwritePrompt = true,
        };

        var folder = Path.GetDirectoryName(suggestedPath);
        if (!string.IsNullOrEmpty(folder) && Directory.Exists(folder))
        {
            dialog.InitialDirectory = folder;
        }

        return dialog.ShowDialog() == true ? dialog.FileName : null;
    }

    public CategoryPick? PickCategory(string detail, string suggestedPattern, IReadOnlyList<CategoryDefinition> options)
    {
        var dialog = new CategorizeDialog(detail, suggestedPattern, options);
        var owner = Application.Current?.MainWindow;
        if (owner is { IsLoaded: true })
        {
            dialog.Owner = owner;
        }

        return dialog.ShowDialog() == true ? dialog.Pick : null;
    }

    public void ShowMessage(string title, string message)
        => MessageBox.Show(message, title, MessageBoxButton.OK, MessageBoxImage.Information);

    public bool Confirm(string title, string message)
        => MessageBox.Show(message, title, MessageBoxButton.OKCancel, MessageBoxImage.Question) == MessageBoxResult.OK;

    private static void ApplyStartFolder(Microsoft.Win32.FileDialog dialog, string? startFolder)
    {
        if (!string.IsNullOrEmpty(startFolder) && Directory.Exists(startFolder))
        {
            dialog.InitialDirectory = startFolder;
        }
    }

    private static void ApplyStartFolder(Microsoft.Win32.OpenFolderDialog dialog, string? startFolder)
    {
        if (!string.IsNullOrEmpty(startFolder) && Directory.Exists(startFolder))
        {
            dialog.InitialDirectory = startFolder;
        }
    }
}

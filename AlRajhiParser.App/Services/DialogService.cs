using System.IO;
using System.Windows;

namespace AlRajhiParser.App.Services;

/// <summary>The dialogs the view models need, kept behind an interface so they can be faked.</summary>
public interface IDialogService
{
    IReadOnlyList<string> PickPdfFiles(string? startFolder);

    string? PickFolder(string? startFolder);

    string? PickDatabase(string? startFolder);

    string? PickCategoryFile(string? startFolder);

    string? PickSaveFile(string suggestedPath, string filter);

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

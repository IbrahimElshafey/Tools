using System.Collections.ObjectModel;
using System.Globalization;
using System.IO;
using AlRajhiParser.Core;
using AlRajhiParser.Core.Services;
using AlRajhiParser.App.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Data.Sqlite;

namespace AlRajhiParser.App.ViewModels;

/// <summary>Where an import run has got to. Every button's enabled state is a function of this.</summary>
public enum ImportState
{
    Idle,
    Queued,
    Scanning,
    Parsing,
    ReadyToSave,
    Saving,
    Done,
    Cancelled,
    Failed,
}

/// <summary>What happened to one file.</summary>
public enum FileStatus
{
    Queued,
    Reading,
    Parsed,
    NoTransactions,
    Failed,
}

/// <summary>One row of the preview grid.</summary>
public sealed partial class ImportFileItem : ObservableObject
{
    public ImportFileItem(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);

        Path = path;
        Name = System.IO.Path.GetFileName(path);

        try
        {
            var info = new FileInfo(path);
            if (info.Exists)
            {
                Size = info.Length;
                Modified = info.LastWriteTime;
            }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or ArgumentException)
        {
            // The grid shows what it can; the parse reports the real reason.
        }
    }

    public string Path { get; }

    public string Name { get; }

    public long Size { get; }

    public DateTime Modified { get; }

    public string SizeText => Size switch
    {
        < 1024 => string.Create(CultureInfo.InvariantCulture, $"{Size} B"),
        < 1024 * 1024 => string.Create(CultureInfo.InvariantCulture, $"{Size / 1024d:0} KB"),
        _ => string.Create(CultureInfo.InvariantCulture, $"{Size / (1024d * 1024):0.0} MB"),
    };

    public string ModifiedText => Modified == default
        ? "-"
        : Modified.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture);

    public string StatusText => Status switch
    {
        FileStatus.Queued => "في الانتظار",
        FileStatus.Reading => "جارٍ القراءة",
        FileStatus.Parsed => "تم التحليل",
        FileStatus.NoTransactions => "لا توجد حركات",
        FileStatus.Failed => "فشل",
        _ => Status.ToString(),
    };

    [ObservableProperty]
    private FileStatus _status;

    [ObservableProperty]
    private int _rows;

    [ObservableProperty]
    private int _duplicates;

    [ObservableProperty]
    private string _message = string.Empty;

    public void Reset()
    {
        Status = FileStatus.Queued;
        Rows = 0;
        Duplicates = 0;
        Message = string.Empty;
    }

    partial void OnStatusChanged(FileStatus value) => OnPropertyChanged(nameof(StatusText));
}

/// <summary>
/// The import page: collect PDFs from files or folders, parse them off the UI thread, and only write to
/// the database when the user asks (or auto-save is on). Cancelling leaves the database untouched and
/// keeps whatever was already read on screen.
/// </summary>
public sealed partial class ImportViewModel : ObservableObject, IDisposable
{
    private const string DefaultStatus = "أضف كشوف الحساب (PDF) أو أفلت مجلداً يحتوي عليها.";

    private readonly IStatementParserFactory _parsers;
    private readonly IStatementStore _store;
    private readonly IDialogService _dialogs;
    private readonly SettingsService _settings;

    private IReadOnlyList<Transaction> _pending = [];
    private CancellationTokenSource? _cancellation;
    private bool _disposed;

    public ImportViewModel(
        IStatementParserFactory parsers,
        IStatementStore store,
        IDialogService dialogs,
        SettingsService settings)
    {
        ArgumentNullException.ThrowIfNull(parsers);
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(dialogs);
        ArgumentNullException.ThrowIfNull(settings);

        _parsers = parsers;
        _store = store;
        _dialogs = dialogs;
        _settings = settings;

        _includeSubfolders = settings.Current.IncludeSubfolders;
        _autoSave = settings.Current.AutoSave;
        _newestText = settings.Current.NewestCount?.ToString(CultureInfo.InvariantCulture) ?? string.Empty;

        Files.CollectionChanged += (_, _) => NotifyCounts();
    }

    /// <summary>The rows the next save would write; empty until a parse has produced something.</summary>
    public ObservableCollection<ImportFileItem> Files { get; } = [];

    public ObservableCollection<ParseWarning> Warnings { get; } = [];

    /// <summary>Raised after a successful save so the shell can reload the database.</summary>
    public event EventHandler<DatabaseResult>? Saved;

    [ObservableProperty]
    private ImportState _state;

    [ObservableProperty]
    private string _statusMessage = DefaultStatus;

    [ObservableProperty]
    private string _progressText = string.Empty;

    [ObservableProperty]
    private double _progressValue;

    [ObservableProperty]
    private string _resultText = string.Empty;

    [ObservableProperty]
    private string _errorMessage = string.Empty;

    [ObservableProperty]
    private bool _showWarnings;

    [ObservableProperty]
    private string? _databasePath;

    [ObservableProperty]
    private string _newestText;

    [ObservableProperty]
    private bool _includeSubfolders;

    [ObservableProperty]
    private bool _autoSave;

    public string StateText => State switch
    {
        ImportState.Idle => "خامل",
        ImportState.Queued => "جاهز للتحليل",
        ImportState.Scanning => "جارٍ الفحص",
        ImportState.Parsing => "جارٍ التحليل",
        ImportState.ReadyToSave => "جاهز للحفظ",
        ImportState.Saving => "جارٍ الحفظ",
        ImportState.Done => "تم الحفظ",
        ImportState.Cancelled => "ملغى",
        ImportState.Failed => "فشل",
        _ => State.ToString(),
    };

    public bool IsBusy => State is ImportState.Parsing or ImportState.Saving;

    public bool HasFiles => Files.Count > 0;

    public bool HasWarnings => Warnings.Count > 0;

    public bool HasError => ErrorMessage.Length > 0;

    public bool HasResult => ResultText.Length > 0;

    public string DatabaseName => string.IsNullOrEmpty(DatabasePath)
        ? "لا توجد قاعدة بيانات مختارة"
        : System.IO.Path.GetFileName(DatabasePath);

    public int PendingRowCount => _pending.Count;

    /// <summary>The <em>Newest N</em> box, or <c>null</c> for every file found.</summary>
    public int? NewestCount
        => int.TryParse(NewestText, NumberStyles.Integer, CultureInfo.InvariantCulture, out var count) && count > 0
            ? count
            : null;

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _cancellation?.Dispose();
        _cancellation = null;
    }

    /// <summary>
    /// Adds whatever was dropped on the page: files are taken as they are, folders are expanded to their
    /// PDFs. Returns how many were added so the view can say so.
    /// </summary>
    public int AddPaths(IEnumerable<string> inputs)
    {
        ArgumentNullException.ThrowIfNull(inputs);

        if (IsBusy)
        {
            return 0;
        }

        var files = new List<string>();
        var folders = new List<string>();
        foreach (var input in inputs)
        {
            if (string.IsNullOrWhiteSpace(input))
            {
                continue;
            }

            if (Directory.Exists(input))
            {
                folders.Add(input);
            }
            else
            {
                files.Add(input);
            }
        }

        if (folders.Count > 0)
        {
            files.AddRange(StatementFiles.Scan(folders, NewestCount, IncludeSubfolders));
            _settings.Current.LastImportFolder = folders[0];
            _settings.Save();
        }

        var added = 0;
        var rejected = 0;
        foreach (var path in files)
        {
            if (AddFile(path))
            {
                added++;
            }
            else
            {
                rejected++;
            }
        }

        if (added > 0)
        {
            State = ImportState.Queued;
            StatusMessage = string.Create(
                CultureInfo.InvariantCulture,
                $"{Files.Count} ملف جاهز. {DescribeRejected(rejected)}");
        }

        return added;
    }

    /// <summary>Empties the preview grid; the database is never touched by this.</summary>
    [RelayCommand(CanExecute = nameof(CanEditFiles))]
    private void Clear()
    {
        Files.Clear();
        Warnings.Clear();
        _pending = [];
        ResultText = string.Empty;
        ErrorMessage = string.Empty;
        ProgressText = string.Empty;
        ProgressValue = 0;
        ShowWarnings = false;
        State = ImportState.Idle;
        StatusMessage = DefaultStatus;
        OnPropertyChanged(nameof(PendingRowCount));
    }

    [RelayCommand(CanExecute = nameof(CanEditFiles))]
    private void AddFiles()
    {
        var picked = _dialogs.PickPdfFiles(_settings.Current.LastImportFolder);
        if (picked.Count == 0)
        {
            return;
        }

        _settings.Current.LastImportFolder = System.IO.Path.GetDirectoryName(picked[0]);
        _settings.Save();
        AddPaths(picked);
    }

    [RelayCommand(CanExecute = nameof(CanEditFiles))]
    private void ParseFolder()
    {
        var folder = _dialogs.PickFolder(_settings.Current.LastImportFolder);
        if (folder is null)
        {
            return;
        }

        AddPaths([folder]);
    }

    [RelayCommand(CanExecute = nameof(CanParse), IncludeCancelCommand = true)]
    private async Task ParseAsync(CancellationToken cancellationToken)
    {
        var parser = _parsers.Create();
        if (parser is null)
        {
            State = ImportState.Failed;
            ErrorMessage = "لا توجد قواعد تصنيف محمّلة؛ اختر ملف التصنيف أولاً.";
            return;
        }

        Warnings.Clear();
        ResultText = string.Empty;
        ErrorMessage = string.Empty;
        ShowWarnings = false;
        _pending = [];
        ProgressValue = 0;

        foreach (var file in Files)
        {
            file.Reset();
        }

        var paths = Files.Select(file => file.Path).ToList();
        var byPath = new Dictionary<string, ImportFileItem>(StringComparer.OrdinalIgnoreCase);
        foreach (var file in Files)
        {
            byPath[file.Path] = file;
        }

        _cancellation?.Dispose();
        _cancellation = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        var cancellation = _cancellation;

        State = ImportState.Scanning;
        StatusMessage = "جارٍ فحص كشوف الحساب…";

        var progress = new System.Progress<ParseProgress>(update => ApplyProgress(update, byPath));

        try
        {
            var result = await Task
                .Run(() => parser.Parse(paths, new ParseOptions(), progress, cancellation.Token), cancellation.Token)
                .ConfigureAwait(true);

            ApplyResult(result, byPath);
            State = ImportState.ReadyToSave;

            if (AutoSave)
            {
                await SaveAsync(CancellationToken.None).ConfigureAwait(true);
            }
        }
        catch (OperationCanceledException)
        {
            State = ImportState.Cancelled;
            StatusMessage = "تم الإلغاء. لم يُكتب شيء في قاعدة البيانات.";
            ProgressText = string.Empty;

            // Whatever was read is kept on screen so the run can be repeated.
            foreach (var file in Files.Where(file => file.Status == FileStatus.Reading))
            {
                file.Status = FileStatus.Queued;
            }
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            State = ImportState.Failed;
            ErrorMessage = exception.Message;
            StatusMessage = "فشل التحليل.";
        }
    }

    [RelayCommand(CanExecute = nameof(CanSave))]
    private async Task SaveAsync(CancellationToken cancellationToken)
    {
        if (DatabasePath is not { Length: > 0 } path || _pending.Count == 0)
        {
            return;
        }

        State = ImportState.Saving;
        StatusMessage = "جارٍ الحفظ في قاعدة البيانات…";
        ProgressText = string.Empty;

        try
        {
            var result = await _store.SaveAsync(path, _pending, cancellationToken).ConfigureAwait(true);

            ResultText = string.Create(
                CultureInfo.InvariantCulture,
                $"{result.Inserted:N0} جديد، {result.Updated:N0} محدّث، {result.Total:N0} الإجمالي");
            StatusMessage = string.Create(CultureInfo.InvariantCulture, $"تم الحفظ في {System.IO.Path.GetFileName(path)}.");
            _pending = [];
            ProgressValue = 1;
            State = ImportState.Done;
            OnPropertyChanged(nameof(PendingRowCount));
            Saved?.Invoke(this, result);
        }
        catch (OperationCanceledException)
        {
            State = ImportState.Cancelled;
            StatusMessage = "أُلغي الحفظ؛ قاعدة البيانات لم تتغير.";
        }
        catch (Exception exception)
            when (exception is SqliteException or IOException or UnauthorizedAccessException or NotSupportedException or ArgumentException)
        {
            State = ImportState.Failed;
            ErrorMessage = exception.Message;
            StatusMessage = "تعذّر الكتابة في قاعدة البيانات.";
        }
    }

    private bool CanEditFiles => State is not (ImportState.Parsing or ImportState.Saving);

    private bool CanParse => Files.Count > 0
                             && State is ImportState.Queued
                                 or ImportState.ReadyToSave
                                 or ImportState.Done
                                 or ImportState.Cancelled
                                 or ImportState.Failed;

    private bool CanSave => State == ImportState.ReadyToSave
                            && _pending.Count > 0
                            && !string.IsNullOrEmpty(DatabasePath);

    private bool AddFile(string path)
    {
        if (!path.EndsWith(".pdf", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        if (Files.Any(file => string.Equals(file.Path, path, StringComparison.OrdinalIgnoreCase)))
        {
            return false;
        }

        var item = new ImportFileItem(path);
        if (!LooksLikePdf(path))
        {
            item.Status = FileStatus.Failed;
            item.Message = "ليس ملف PDF (لا يحتوي على ترويسة %PDF-).";
            Files.Add(item);
            return true;
        }

        Files.Add(item);
        return true;
    }

    /// <summary>A renamed text file must be reported, not handed to the reader to throw on.</summary>
    private static bool LooksLikePdf(string path)
    {
        try
        {
            using var stream = File.OpenRead(path);
            Span<byte> header = stackalloc byte[5];
            return stream.Read(header) == header.Length
                   && header[0] == (byte)'%'
                   && header[1] == (byte)'P'
                   && header[2] == (byte)'D'
                   && header[3] == (byte)'F'
                   && header[4] == (byte)'-';
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    private void ApplyProgress(ParseProgress update, Dictionary<string, ImportFileItem> byPath)
    {
        if (!byPath.TryGetValue(update.File, out var item))
        {
            return;
        }

        switch (update.Stage)
        {
            case ParseStage.Scanning:
                StatusMessage = "جارٍ فحص كشوف الحساب…";
                break;

            case ParseStage.Reading:
                item.Status = FileStatus.Reading;
                ProgressValue = update.Total > 0 ? (update.Index - 1) / (double)update.Total : 0;
                ProgressText = string.Create(
                    CultureInfo.InvariantCulture,
                    $"قراءة {item.Name} ({update.Index}/{update.Total})");
                StatusMessage = ProgressText;
                break;

            case ParseStage.Extracting:
                ProgressText = string.Create(CultureInfo.InvariantCulture, $"استخراج {item.Name}…");
                break;

            case ParseStage.Classifying:
                ProgressText = string.Create(CultureInfo.InvariantCulture, $"تصنيف {item.Name}…");
                break;

            default:
                break;
        }
    }

    private void ApplyResult(ParseResult result, Dictionary<string, ImportFileItem> byPath)
    {
        foreach (var warning in result.Warnings)
        {
            Warnings.Add(warning);
        }

        // Duplicates are counted the way the parser removes them, so the per-file figure and the total agree.
        var seen = new HashSet<TransactionKey>();
        foreach (var statement in result.Statements)
        {
            var unique = 0;
            var repeats = 0;
            foreach (var transaction in statement.Visible)
            {
                if (seen.Add(TransactionKey.Of(transaction)))
                {
                    unique++;
                }
                else
                {
                    repeats++;
                }
            }

            if (byPath.TryGetValue(statement.Path, out var item))
            {
                item.Rows = unique;
                item.Duplicates = repeats;
                item.Status = unique > 0 ? FileStatus.Parsed : FileStatus.NoTransactions;
            }
        }

        foreach (var file in Files)
        {
            if (file.Status != FileStatus.Queued)
            {
                continue;
            }

            var error = Warnings.FirstOrDefault(warning =>
                warning.Severity == WarningSeverity.Error
                && string.Equals(warning.File, file.Path, StringComparison.OrdinalIgnoreCase));

            file.Status = error is null ? FileStatus.NoTransactions : FileStatus.Failed;
            file.Message = error?.Message ?? "لم يتم العثور على حركات.";
        }

        _pending = result.Transactions;

        var parsed = Files.Count(file => file.Status == FileStatus.Parsed);
        var failed = Files.Count(file => file.Status == FileStatus.Failed);
        var failedText = failed > 0 ? $" · {failed} فشل" : string.Empty;
        ResultText = string.Create(
            CultureInfo.InvariantCulture,
            $"{result.Transactions.Count:N0} حركة من {parsed} ملف · {result.DuplicatesSkipped:N0} مكرر تم تجاوزه{failedText}");

        ShowWarnings = Warnings.Count > 0;
        ProgressValue = 1;
        ProgressText = string.Empty;
        StatusMessage = string.Create(
            CultureInfo.InvariantCulture,
            $"تم تحليل {result.Transactions.Count:N0} حركة. لا شيء يُحفظ حتى تضغط حفظ.");

        OnPropertyChanged(nameof(PendingRowCount));
        OnPropertyChanged(nameof(HasWarnings));
        OnPropertyChanged(nameof(HasResult));
    }

    private static string DescribeRejected(int rejected)
        => rejected == 0 ? string.Empty : $"{rejected} عنصر كان مضافاً بالفعل أو ليس ملف PDF.";

    private void NotifyCounts()
    {
        OnPropertyChanged(nameof(HasFiles));
        AddFilesCommand.NotifyCanExecuteChanged();
        ParseFolderCommand.NotifyCanExecuteChanged();
        ClearCommand.NotifyCanExecuteChanged();
        ParseCommand.NotifyCanExecuteChanged();
        SaveCommand.NotifyCanExecuteChanged();
    }

    partial void OnStateChanged(ImportState value)
    {
        OnPropertyChanged(nameof(StateText));
        OnPropertyChanged(nameof(IsBusy));
        NotifyCounts();
    }

    partial void OnDatabasePathChanged(string? value)
    {
        OnPropertyChanged(nameof(DatabaseName));
        SaveCommand.NotifyCanExecuteChanged();
    }

    partial void OnErrorMessageChanged(string value) => OnPropertyChanged(nameof(HasError));

    partial void OnResultTextChanged(string value) => OnPropertyChanged(nameof(HasResult));

    partial void OnNewestTextChanged(string value)
    {
        _settings.Current.NewestCount = NewestCount;
        _settings.Save();
    }

    partial void OnIncludeSubfoldersChanged(bool value)
    {
        _settings.Current.IncludeSubfolders = value;
        _settings.Save();
    }

    partial void OnAutoSaveChanged(bool value)
    {
        _settings.Current.AutoSave = value;
        _settings.Save();
    }
}

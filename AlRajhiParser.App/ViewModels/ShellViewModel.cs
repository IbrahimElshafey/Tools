using System.Collections.ObjectModel;
using System.Globalization;
using System.IO;
using AlRajhiParser.App.Services;
using AlRajhiParser.Core;
using AlRajhiParser.Core.Classification;
using AlRajhiParser.Core.Storage;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Data.Sqlite;

namespace AlRajhiParser.App.ViewModels;

/// <summary>
/// The window's brain: it owns the database, the category rules, the filter every page shares, and the
/// navigation. A page never loads or totals anything itself — the shell builds one
/// <see cref="ReportModel"/> per filter and hands it to every page, so no two pages can disagree.
/// </summary>
public sealed partial class ShellViewModel : ObservableObject, IDisposable
{
    /// <summary>The entry a combo box shows when it is not narrowing anything.</summary>
    public const string AllLabel = "الكل";

    /// <summary>How long the filter bar waits before rebuilding, so typing does not rebuild per keystroke.</summary>
    private static readonly TimeSpan RebuildDelay = TimeSpan.FromMilliseconds(250);

    /// <summary>How many filters the back button can walk back through.</summary>
    private const int HistoryDepth = 10;

    private readonly SettingsService _settings;
    private readonly IDialogService _dialogs;
    private readonly ClassifierService _classifier;
    private readonly IStatementStore _store;
    private readonly IReportModelFactory _models;
    private readonly IReportRenderer _renderer;
    private readonly List<ReportFilter> _history = [];
    private readonly Dictionary<string, string> _flowKeyByLabel = new(StringComparer.Ordinal);

    private IReadOnlyList<StoredTransaction> _rows = [];
    private ReportFilter _filter = ReportFilter.Empty;
    private ReportModel? _model;
    private CancellationTokenSource? _rebuild;
    private bool _suppressFilterChange;
    private bool _disposed;

    public ShellViewModel(
        SettingsService settings,
        IDialogService dialogs,
        ClassifierService classifier,
        IStatementStore store,
        IStatementParserFactory parsers,
        IReportModelFactory models,
        IReportRenderer renderer,
        IClipboardService clipboard)
    {
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(dialogs);
        ArgumentNullException.ThrowIfNull(classifier);
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(parsers);
        ArgumentNullException.ThrowIfNull(models);
        ArgumentNullException.ThrowIfNull(renderer);
        ArgumentNullException.ThrowIfNull(clipboard);

        _settings = settings;
        _dialogs = dialogs;
        _classifier = classifier;
        _store = store;
        _models = models;
        _renderer = renderer;

        Overview = new OverviewPageViewModel();
        Expenses = new ExpensesPageViewModel();
        Categories = new CategoriesPageViewModel();
        Monthly = new MonthlyPageViewModel();
        Merchants = new MerchantsPageViewModel();
        Savings = new SavingsPageViewModel();
        Abroad = new AbroadPageViewModel();
        Refunds = new RefundsPageViewModel();
        Worklist = new WorklistPageViewModel(clipboard, dialogs);
        Rows = new RowsPageViewModel(clipboard);
        Import = new ImportViewModel(parsers, store, dialogs, settings);

        Import.Saved += OnImported;
        Worklist.Categorize += OnCategorize;

        Pages =
        [
            new NavigationItem("import", "استيراد", null),
            new NavigationItem("overview", "نظرة عامة", Overview),
            new NavigationItem("expenses", "المصروفات", Expenses),
            new NavigationItem("categories", "المجموعات", Categories),
            new NavigationItem("monthly", "شهري", Monthly),
            new NavigationItem("merchants", "التجار", Merchants),
            new NavigationItem("savings", "مدخرات", Savings),
            new NavigationItem("abroad", "خارجياً", Abroad),
            new NavigationItem("refunds", "المسترد", Refunds),
            new NavigationItem("worklist", "غير مصنف", Worklist),
            new NavigationItem("rows", "الحركات", Rows),
        ];

        foreach (var page in ReportPages)
        {
            page.DrillDown += OnDrillDown;
        }

        _selectedNavigation = Pages[0];
        _databasePath = settings.Current.DatabasePath;
        _emptyMessage = "اختر قاعدة بيانات أو استورد كشفاً.";
    }

    public IReadOnlyList<NavigationItem> Pages { get; }

    public ImportViewModel Import { get; }

    public OverviewPageViewModel Overview { get; }

    public ExpensesPageViewModel Expenses { get; }

    public CategoriesPageViewModel Categories { get; }

    public MonthlyPageViewModel Monthly { get; }

    public MerchantsPageViewModel Merchants { get; }

    public SavingsPageViewModel Savings { get; }

    public AbroadPageViewModel Abroad { get; }

    public RefundsPageViewModel Refunds { get; }

    public WorklistPageViewModel Worklist { get; }

    public RowsPageViewModel Rows { get; }

    public ObservableCollection<string> Accounts { get; } = [AllLabel];

    public ObservableCollection<string> Flows { get; } = [AllLabel];

    public ObservableCollection<string> CategoryOptions { get; } = [AllLabel];

    public ObservableCollection<string> Groups { get; } = [AllLabel];

    private IEnumerable<ReportPageViewModel> ReportPages
        => [Overview, Expenses, Categories, Monthly, Merchants, Savings, Abroad, Refunds, Worklist, Rows];

    [ObservableProperty]
    private NavigationItem? _selectedNavigation;

    [ObservableProperty]
    private string? _databasePath;

    [ObservableProperty]
    private string _categoryPath = string.Empty;

    [ObservableProperty]
    private int _ruleCount;

    [ObservableProperty]
    private int _rowCount;

    [ObservableProperty]
    private int _accountCount;

    [ObservableProperty]
    private string _dateRange = "-";

    [ObservableProperty]
    private string _filterSummary = "لا توجد مرشحات";

    [ObservableProperty]
    private string _statusText = "جاهز.";

    [ObservableProperty]
    private string _lastImportText = string.Empty;

    [ObservableProperty]
    private string _emptyMessage;

    [ObservableProperty]
    private bool _isBusy;

    [ObservableProperty]
    private string _errorMessage = string.Empty;

    [ObservableProperty]
    private DateTime? _filterFrom;

    [ObservableProperty]
    private DateTime? _filterTo;

    [ObservableProperty]
    private string _filterAccount = AllLabel;

    [ObservableProperty]
    private string _filterFlow = AllLabel;

    [ObservableProperty]
    private string _filterCategory = AllLabel;

    [ObservableProperty]
    private string _filterGroup = AllLabel;

    [ObservableProperty]
    private string _filterSearch = string.Empty;

    /// <summary>Whatever the content host should show: the import page or a report page.</summary>
    public object Content => SelectedNavigation?.Page ?? (object)Import;

    public ReportPageViewModel? CurrentPage => SelectedNavigation?.Page;

    public bool IsImportPage => SelectedNavigation?.Page is null;

    /// <summary>False when there is no model, so the shell shows the empty state instead of a page.</summary>
    public bool HasContent => _model is not null;

    public bool IsEmpty => _model is null;

    public bool HasError => ErrorMessage.Length > 0;

    public bool HasLastImport => LastImportText.Length > 0;

    public string WindowTitle => IsImportPage || CurrentPage is null
        ? "Al Rajhi Parser"
        : $"Al Rajhi Parser · {CurrentPage.Title}";

    public string DatabaseName => string.IsNullOrEmpty(DatabasePath)
        ? "لا توجد قاعدة بيانات"
        : Path.GetFileName(DatabasePath);

    /// <summary>Loads the rules and the database the last session left behind.</summary>
    public async Task InitializeAsync()
    {
        _classifier.Load(_settings.Current.CategoryPath);
        CategoryPath = _classifier.FilePath ?? string.Empty;
        RuleCount = _classifier.RuleCount;
        RefreshCategories();
        Import.DatabasePath = DatabasePath;

        if (string.IsNullOrEmpty(DatabasePath))
        {
            DatabasePath = DatabaseExporter.FindDefault(_classifier.FilePath);
        }

        var last = Pages.FirstOrDefault(item =>
            string.Equals(item.Key, _settings.Current.LastPage, StringComparison.OrdinalIgnoreCase));
        SelectedNavigation = last ?? Pages[0];

        await LoadDatabaseAsync().ConfigureAwait(true);
    }

    /// <summary>Reloads the rows from the database and rebuilds every page.</summary>
    [RelayCommand]
    private async Task LoadDatabaseAsync()
    {
        var path = DatabasePath;
        if (string.IsNullOrEmpty(path))
        {
            ShowEmpty("لا توجد قاعدة بيانات. اختر واحدة أو استورد كشفاً.");
            return;
        }

        if (!File.Exists(path))
        {
            ShowEmpty(string.Create(CultureInfo.InvariantCulture, $"'{path}' غير موجود بعد. استورد كشفاً لإنشائه."));
            return;
        }

        IsBusy = true;
        StatusText = "جارٍ تحميل قاعدة البيانات…";
        ErrorMessage = string.Empty;

        try
        {
            _rows = await _store.LoadAsync(path, CancellationToken.None).ConfigureAwait(true);

            RowCount = _rows.Count;
            AccountCount = _rows.Select(row => row.Account).Distinct(StringComparer.Ordinal).Count();
            var dates = _rows.Select(row => row.Date).ToList();
            DateRange = dates.Count == 0
                ? "-"
                : string.Create(
                    CultureInfo.InvariantCulture,
                    $"{dates.Min(StringComparer.Ordinal)} → {dates.Max(StringComparer.Ordinal)}");

            UpdateFacets();
            await RebuildAsync(CancellationToken.None).ConfigureAwait(true);
            StatusText = string.Create(CultureInfo.InvariantCulture, $"تم تحميل {_rows.Count:N0} حركة من {Path.GetFileName(path)}.");
        }
        catch (Exception exception)
            when (exception is SqliteException or IOException or UnauthorizedAccessException or ArgumentException or InvalidOperationException)
        {
            ShowEmpty(string.Create(CultureInfo.InvariantCulture, $"تعذر قراءة قاعدة البيانات: {exception.Message}"));
            ErrorMessage = exception.Message;
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    private async Task OpenDatabaseAsync()
    {
        var picked = _dialogs.PickDatabase(DatabasePath is null ? null : Path.GetDirectoryName(DatabasePath));
        if (picked is null)
        {
            return;
        }

        DatabasePath = picked;
        _settings.Current.DatabasePath = picked;
        _settings.Save();
        await LoadDatabaseAsync().ConfigureAwait(true);
    }

    [RelayCommand]
    private void ChooseCategoryFile()
    {
        var picked = _dialogs.PickCategoryFile(_classifier.FilePath);
        if (picked is null)
        {
            return;
        }

        if (!_classifier.Load(picked))
        {
            ErrorMessage = _classifier.Warnings.Count > 0 ? _classifier.Warnings[0] : "تعذرت قراءة ملف التصنيف.";
            return;
        }

        _settings.Current.CategoryPath = picked;
        _settings.Save();
        CategoryPath = picked;
        RuleCount = _classifier.RuleCount;
        RefreshCategories();
        ErrorMessage = string.Empty;
        StatusText = string.Create(CultureInfo.InvariantCulture, $"تم تحميل {RuleCount} قاعدة تصنيف.");
    }

    /// <summary>Re-runs the current rules over the stored rows; nothing is re-parsed.</summary>
    [RelayCommand]
    private async Task ReclassifyAsync()
    {
        if (DatabasePath is not { Length: > 0 } path || _classifier.Current is not { } classifier)
        {
            return;
        }

        IsBusy = true;
        try
        {
            var result = await _store.RecategorizeAsync(path, classifier, CancellationToken.None).ConfigureAwait(true);
            LastImportText = string.Create(
                CultureInfo.InvariantCulture,
                $"{result.Updated:N0} حركة أُعيد تصنيفها، {result.Total:N0} الإجمالي");
            OnPropertyChanged(nameof(HasLastImport));
            await LoadDatabaseAsync().ConfigureAwait(true);
        }
        catch (Exception exception)
            when (exception is SqliteException or IOException or UnauthorizedAccessException or ArgumentException)
        {
            ErrorMessage = exception.Message;
        }
        finally
        {
            IsBusy = false;
        }
    }

    /// <summary>
    /// Turns the category the user picked into a rule, reloads the rules and re-runs them over the stored
    /// rows, so the merchant leaves the work list without a rebuild.
    /// </summary>
    private async Task CategorizeAsync(CategorizeRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);

        if (_classifier.FilePath is not { Length: > 0 } path || _classifier.Current is not { } classifier)
        {
            _dialogs.ShowMessage("تصنيف", "لم يتم تحميل قواعد التصنيف - اختر ملف تصنيف أولاً.");
            return;
        }

        var definition = classifier.Categories.FirstOrDefault(
            category => string.Equals(category.Name, request.Pick.Category, StringComparison.Ordinal));

        IsBusy = true;
        try
        {
            CategoryRuleWriter.AddRule(
                path,
                request.Pick.Category,
                request.Pick.Pattern,
                definition?.Group,
                definition?.Flow);

            if (!_classifier.Load(path))
            {
                ErrorMessage = _classifier.Warnings.Count > 0
                    ? _classifier.Warnings[0]
                    : "تعذرت قراءة ملف التصنيف بعد إضافة القاعدة.";
                return;
            }

            RuleCount = _classifier.RuleCount;
            RefreshCategories();
            ErrorMessage = string.Empty;

            await ReclassifyAsync().ConfigureAwait(true);

            StatusText = string.Create(
                CultureInfo.InvariantCulture,
                $"'{request.Row.Merchant}' أصبح '{request.Pick.Category}' - القواعد الآن {RuleCount:N0}.");
        }
        catch (Exception exception)
            when (exception is IOException or UnauthorizedAccessException or InvalidDataException or SqliteException)
        {
            ErrorMessage = exception.Message;
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    private async Task ExportPdfAsync()
    {
        if (_model is null || DatabasePath is not { Length: > 0 } path)
        {
            _dialogs.ShowMessage("تصدير", "لا يوجد شيء للتصدير بعد.");
            return;
        }

        var target = _dialogs.PickSaveFile(AlRajhiParser.Pdf.PdfReporter.DefaultPath(path), "PDF (*.pdf)|*.pdf");
        if (target is null)
        {
            return;
        }

        IsBusy = true;
        try
        {
            var written = await _renderer.RenderAsync(_model, target, CancellationToken.None).ConfigureAwait(true);
            StatusText = string.Create(CultureInfo.InvariantCulture, $"تم حفظ التقرير في {written}.");
        }
        catch (Exception exception)
            when (exception is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            ErrorMessage = exception.Message;
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    private void ClearFilter() => SetFilter(ReportFilter.Empty, pushHistory: true);

    [RelayCommand(CanExecute = nameof(CanGoBack))]
    private void Back()
    {
        if (_history.Count == 0)
        {
            return;
        }

        var previous = _history[^1];
        _history.RemoveAt(_history.Count - 1);
        SetFilter(previous, pushHistory: false);
    }

    [RelayCommand]
    private void OpenImport() => SelectedNavigation = Pages[0];

    private bool CanGoBack => _history.Count > 0;

    public void RememberWindowBounds(WindowBounds bounds)
    {
        ArgumentNullException.ThrowIfNull(bounds);

        _settings.Current.Window = bounds;
        _settings.Save();
    }

    /// <summary>The bounds the window should open with, or <c>null</c> for the defaults.</summary>
    public WindowBounds SavedWindowBounds => _settings.Current.Window;

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _rebuild?.Dispose();
        _rebuild = null;

        foreach (var page in ReportPages)
        {
            page.DrillDown -= OnDrillDown;
        }

        Worklist.Categorize -= OnCategorize;
        Import.Saved -= OnImported;
        Import.Dispose();
    }

    private async Task RebuildAsync(CancellationToken cancellationToken)
    {
        if (_classifier.Current is not { } classifier)
        {
            ShowEmpty("لم يتم تحميل قواعد التصنيف - اختر ملف تصنيف.");
            return;
        }

        if (_rows.Count == 0)
        {
            ShowEmpty("لا توجد حركات بعد - استورد كشفاً.");
            return;
        }

        var build = await _models
            .BuildAsync(DatabasePath ?? string.Empty, _rows, _filter, classifier, cancellationToken)
            .ConfigureAwait(true);

        if (cancellationToken.IsCancellationRequested)
        {
            return;
        }

        if (build.Model is null)
        {
            ShowEmpty("لا توجد حركات مطابقة لهذه المرشحات.");
            FilterSummary = _filter.Describe();
            return;
        }

        _model = build.Model;
        foreach (var page in ReportPages)
        {
            page.Apply(build.Model);
        }

        Rows.ApplyRows(build.Rows);
        FilterSummary = _filter.Describe();
        OnPropertyChanged(nameof(HasContent));
        OnPropertyChanged(nameof(IsEmpty));
    }

    private void ShowEmpty(string message)
    {
        _model = null;
        EmptyMessage = message;

        foreach (var page in ReportPages)
        {
            page.ShowEmpty(message);
        }

        OnPropertyChanged(nameof(HasContent));
        OnPropertyChanged(nameof(IsEmpty));
    }

    private void UpdateFacets()
    {
        Fill(Accounts, _rows.Select(row => row.Account));
        Fill(Groups, _rows.Select(row => row.CategoryGroup));
        Fill(CategoryOptions, _rows.Select(row => row.Category));

        _flowKeyByLabel.Clear();
        Flows.Clear();
        Flows.Add(AllLabel);
        foreach (var flow in _rows.Select(row => row.Flow).Distinct(StringComparer.Ordinal).OrderBy(flow => flow, StringComparer.Ordinal))
        {
            var label = FlowLabels.Name(flow);
            if (_flowKeyByLabel.TryAdd(label, flow))
            {
                Flows.Add(label);
            }
        }

        ShowFilter(_filter);
    }

    private static void Fill(ObservableCollection<string> target, IEnumerable<string> values)
    {
        target.Clear();
        target.Add(AllLabel);
        foreach (var value in values.Where(value => value.Length > 0).Distinct(StringComparer.Ordinal).OrderBy(value => value, StringComparer.Ordinal))
        {
            target.Add(value);
        }
    }

    private void ScheduleRebuild()
    {
        _rebuild?.Cancel();
        _rebuild?.Dispose();
        _rebuild = new CancellationTokenSource();
        var token = _rebuild.Token;
        _ = RebuildAfterDelayAsync(token);
    }

    private async Task RebuildAfterDelayAsync(CancellationToken token)
    {
        try
        {
            await Task.Delay(RebuildDelay, token).ConfigureAwait(true);
            if (token.IsCancellationRequested)
            {
                return;
            }

            IsBusy = true;
            await RebuildAsync(token).ConfigureAwait(true);
        }
        catch (OperationCanceledException)
        {
            // A newer keystroke replaced this rebuild.
        }
        catch (Exception exception) when (exception is InvalidOperationException or ArgumentException)
        {
            ErrorMessage = exception.Message;
        }
        finally
        {
            if (!token.IsCancellationRequested)
            {
                IsBusy = false;
            }
        }
    }

    private void SetFilter(ReportFilter filter, bool pushHistory)
    {
        if (pushHistory)
        {
            _history.Add(_filter);
            if (_history.Count > HistoryDepth)
            {
                _history.RemoveAt(0);
            }

            BackCommand.NotifyCanExecuteChanged();
        }

        _filter = filter;
        ShowFilter(filter);
        ScheduleRebuild();
    }

    /// <summary>Pushes the filter into the bar without triggering a second rebuild.</summary>
    private void ShowFilter(ReportFilter filter)
    {
        _suppressFilterChange = true;
        try
        {
            FilterFrom = filter.From?.ToDateTime(TimeOnly.MinValue);
            FilterTo = filter.To?.ToDateTime(TimeOnly.MinValue);
            FilterAccount = filter.Account ?? AllLabel;
            FilterFlow = filter.Flow is { } flow && _flowKeyByLabel.ContainsValue(flow)
                ? FlowLabels.Name(flow)
                : AllLabel;
            FilterCategory = filter.Category ?? AllLabel;
            FilterGroup = filter.Group ?? AllLabel;
            FilterSearch = filter.Text ?? string.Empty;
        }
        finally
        {
            _suppressFilterChange = false;
        }
    }

    private ReportFilter BuildFilter() => new()
    {
        From = FilterFrom is { } from ? DateOnly.FromDateTime(from) : null,
        To = FilterTo is { } to ? DateOnly.FromDateTime(to) : null,
        Account = Pick(FilterAccount),
        Flow = FilterFlow is { } label && _flowKeyByLabel.TryGetValue(label, out var flow) ? flow : null,
        Category = Pick(FilterCategory),
        Group = Pick(FilterGroup),
        Text = string.IsNullOrWhiteSpace(FilterSearch) ? null : FilterSearch.Trim(),
    };

    private static string? Pick(string? value)
        => string.IsNullOrEmpty(value) || string.Equals(value, AllLabel, StringComparison.Ordinal) ? null : value;

    private void OnFilterChanged()
    {
        if (_suppressFilterChange || _disposed)
        {
            return;
        }

        _filter = BuildFilter();
        ScheduleRebuild();
    }

    private void OnDrillDown(object? sender, DrillDownRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);

        var merged = _filter with
        {
            From = request.Month is { } month ? MonthStart(month) : _filter.From,
            To = request.Month is { } month2 ? MonthEnd(month2) : _filter.To,
            Account = request.Account ?? _filter.Account,
            Flow = request.Flow ?? _filter.Flow,
            Category = request.Category ?? _filter.Category,
            Group = request.Group ?? _filter.Group,
            Merchant = request.Merchant ?? _filter.Merchant,
            Text = request.Text ?? _filter.Text,
        };

        SetFilter(merged, pushHistory: true);

        // The click asked for the rows behind the figure, so that is where the window goes.
        SelectedNavigation = Pages.First(item => item.Key == "rows");
    }

    private static DateOnly? MonthStart(string month)
        => month.Length >= 7 && DateOnly.TryParseExact(month[..7] + "-01", "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var start)
            ? start
            : null;

    private static DateOnly? MonthEnd(string month)
    {
        var start = MonthStart(month);
        return start?.AddMonths(1).AddDays(-1);
    }

    private void OnImported(object? sender, DatabaseResult result)
    {
        ArgumentNullException.ThrowIfNull(result);

        LastImportText = string.Create(
            CultureInfo.InvariantCulture,
            $"{result.Inserted:N0} جديد، {result.Updated:N0} محدّث، {result.Total:N0} الإجمالي");
        OnPropertyChanged(nameof(HasLastImport));
        _ = LoadDatabaseAsync();
    }

    /// <summary>Hands the work list the categories the rules in force name, for the categorize prompt.</summary>
    private void RefreshCategories() => Worklist.Categories = _classifier.Current?.Categories ?? [];

    private void OnCategorize(object? sender, CategorizeRequest request) => _ = CategorizeAsync(request);

    partial void OnSelectedNavigationChanged(NavigationItem? value)
    {
        OnPropertyChanged(nameof(Content));
        OnPropertyChanged(nameof(CurrentPage));
        OnPropertyChanged(nameof(IsImportPage));
        OnPropertyChanged(nameof(WindowTitle));

        _settings.Current.LastPage = value?.Key;
        _settings.Save();
    }

    partial void OnDatabasePathChanged(string? value)
    {
        Import.DatabasePath = value;
        OnPropertyChanged(nameof(DatabaseName));
    }

    partial void OnErrorMessageChanged(string value) => OnPropertyChanged(nameof(HasError));

    partial void OnLastImportTextChanged(string value) => OnPropertyChanged(nameof(HasLastImport));

    partial void OnFilterFromChanged(DateTime? value) => OnFilterChanged();

    partial void OnFilterToChanged(DateTime? value) => OnFilterChanged();

    partial void OnFilterAccountChanged(string value) => OnFilterChanged();

    partial void OnFilterFlowChanged(string value) => OnFilterChanged();

    partial void OnFilterCategoryChanged(string value) => OnFilterChanged();

    partial void OnFilterGroupChanged(string value) => OnFilterChanged();

    partial void OnFilterSearchChanged(string value) => OnFilterChanged();
}

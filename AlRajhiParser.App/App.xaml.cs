using System.IO;
using System.Windows;
using System.Windows.Threading;
using AlRajhiParser.App.Services;
using AlRajhiParser.App.ViewModels;
using AlRajhiParser.App.Views;
using AlRajhiParser.Core.Storage;
using AlRajhiParser.Pdf;

namespace AlRajhiParser.App;

/// <summary>
/// The composition root. The window is built by hand rather than through a container: the object graph is
/// one window deep, and a container would only hide which service talks to which.
/// </summary>
public partial class App : Application, IDisposable
{
    private ShellViewModel? _shell;
    private SettingsService? _settings;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        DispatcherUnhandledException += OnDispatcherUnhandledException;
        AppDomain.CurrentDomain.UnhandledException += OnUnhandledException;

        _settings = new SettingsService();
        var classifier = new ClassifierService();

        _shell = new ShellViewModel(
            _settings,
            new DialogService(),
            classifier,
            new SqliteStatementStore(),
            new StatementParserFactory(classifier),
            new ReportModelFactory(),
            new PdfReporter(),
            new ClipboardService());

        var window = new ShellWindow { DataContext = _shell };
        MainWindow = window;
        window.Show();

        _ = _shell.InitializeAsync();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        // The debounced save would lose the last bounds change if the process just died.
        Dispose();
        base.OnExit(e);
    }

    public void Dispose()
    {
        _shell?.Dispose();
        _shell = null;
        _settings?.Flush();
        _settings?.Dispose();
        _settings = null;
        GC.SuppressFinalize(this);
    }

    private static void OnDispatcherUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        Log(e.Exception);
        MessageBox.Show(
            e.Exception.Message,
            "Al Rajhi Parser",
            MessageBoxButton.OK,
            MessageBoxImage.Error);
        e.Handled = true;
    }

    private static void OnUnhandledException(object sender, UnhandledExceptionEventArgs e)
    {
        if (e.ExceptionObject is Exception exception)
        {
            Log(exception);
        }
    }

    private static void Log(Exception exception)
    {
        try
        {
            var folder = Path.Combine(SettingsService.DefaultFolder, "logs");
            Directory.CreateDirectory(folder);
            var file = Path.Combine(
                folder,
                $"crash-{DateTime.Now:yyyyMMdd-HHmmss}.log");
            File.WriteAllText(file, exception.ToString());
        }
        catch (Exception writeFailure) when (writeFailure is IOException or UnauthorizedAccessException)
        {
            // There is nowhere left to report this; the dialog already showed the message.
        }
    }
}

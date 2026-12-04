using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Windows;

namespace AlRajhiParser.App.Services;

/// <summary>Everything the app remembers between launches.</summary>
public sealed class AppSettings
{
    public string? DatabasePath { get; set; }

    public string? CategoryPath { get; set; }

    public string? LastImportFolder { get; set; }

    public bool IncludeSubfolders { get; set; }

    public bool AutoSave { get; set; }

    public int? NewestCount { get; set; }

    public WindowBounds Window { get; set; } = new();

    public string? LastPage { get; set; }

    public string? ChartPalette { get; set; }
}

/// <summary>The shell window's last position and state.</summary>
public sealed class WindowBounds
{
    public double Left { get; set; } = double.NaN;

    public double Top { get; set; } = double.NaN;

    public double Width { get; set; } = 1280;

    public double Height { get; set; } = 820;

    public string State { get; set; } = "Normal";

    public WindowState ToWindowState()
        => Enum.TryParse<WindowState>(State, ignoreCase: true, out var state) ? state : WindowState.Normal;
}

/// <summary>
/// Reads and writes <c>%LOCALAPPDATA%\AlRajhiParser\settings.json</c>. A corrupt or missing file is never
/// an error: the app opens with defaults rather than refusing to start. Saves are debounced because the
/// window bounds change on every drag.
/// </summary>
public sealed class SettingsService : IDisposable
{
    private static readonly JsonSerializerOptions SerializerOptions = new()
    {
        WriteIndented = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,

        // An unsaved window position is NaN, and the default writer refuses infinity and NaN.
        NumberHandling = JsonNumberHandling.AllowNamedFloatingPointLiterals,
    };

    private readonly string _path;
    private readonly TimeSpan _debounce;
    private readonly object _gate = new();
    private Timer? _timer;
    private bool _disposed;

    public SettingsService()
        : this(DefaultPath, TimeSpan.FromMilliseconds(500))
    {
    }

    public SettingsService(string path, TimeSpan debounce)
    {
        _path = path;
        _debounce = debounce;
        Current = Load();
    }

    public static string DefaultFolder
        => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "AlRajhiParser");

    public static string DefaultPath => Path.Combine(DefaultFolder, "settings.json");

    public string FilePath => _path;

    public AppSettings Current { get; private set; }

    /// <summary>Queues a write; the last change within the debounce window wins.</summary>
    public void Save()
    {
        lock (_gate)
        {
            if (_disposed)
            {
                return;
            }

            _timer ??= new Timer(_ => Flush(), null, Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
            _timer.Change(_debounce, Timeout.InfiniteTimeSpan);
        }
    }

    /// <summary>Writes immediately. Used on shutdown, where a queued write would be lost.</summary>
    public void Flush()
    {
        // This also runs from a timer thread, where an escaping exception would take the process down.
        try
        {
            string json;
            lock (_gate)
            {
                if (_disposed)
                {
                    return;
                }

                json = JsonSerializer.Serialize(Current, SerializerOptions);
            }

            var folder = Path.GetDirectoryName(_path);
            if (!string.IsNullOrEmpty(folder))
            {
                Directory.CreateDirectory(folder);
            }

            File.WriteAllText(_path, json);
        }
        catch (Exception exception)
            when (exception is IOException or UnauthorizedAccessException or NotSupportedException or ArgumentException)
        {
            // Losing settings is annoying, crashing on exit is worse.
        }
    }

    public void Dispose()
    {
        lock (_gate)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            _timer?.Dispose();
            _timer = null;
        }
    }

    private AppSettings Load()
    {
        try
        {
            if (!File.Exists(_path))
            {
                return new AppSettings();
            }

            var json = File.ReadAllText(_path);
            return JsonSerializer.Deserialize<AppSettings>(json, SerializerOptions) ?? new AppSettings();
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or JsonException)
        {
            return new AppSettings();
        }
    }
}

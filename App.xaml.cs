using System.Windows;
using NetworkDownloadTray.Models;
using NetworkDownloadTray.Services;

namespace NetworkDownloadTray;

public partial class App : Application
{
    private DownloadMonitorService? _monitor;
    private readonly SettingsService _settingsService = new();
    private TrayIconService? _tray;
    private MainWindow? _window;
    private AppSettings? _settings;
    private WindowsStartupService? _startup;
    private static readonly TimeSpan TrimDelay = TimeSpan.FromSeconds(5);
    private MemoryTrimScheduler? _trim;
    private SingleInstance? _instance;

    public bool IsExiting { get; private set; }

    public void ShutdownApplication()
    {
        if (IsExiting) return;
        IsExiting = true;
        Shutdown();
    }

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        _instance = new SingleInstance(@"Local\NetworkDownloadTray");
        if (!_instance.IsFirst)
        {
            if (!_instance.SignalFirst())
                MessageBox.Show("Network Download Tray is already running. Use Open from its tray menu.");
            Shutdown();
            return;
        }
        AppSettings settings = _settingsService.Load();
        var startup = new WindowsStartupService();
        try { settings.AutoStartWithWindows = startup.IsEnabled(); }
        catch (Exception ex) { AppLog.Error("Read startup status", ex); }

        _monitor = new DownloadMonitorService();
        _monitor.ConfigureAdapters(settings.AdapterOverrides);
        _settings = settings; _startup = startup;
        _tray = new TrayIconService(OpenWindow, ShutdownApplication);
        _tray.Update(new(0, "Starting", true, true));
        _monitor.SampleUpdated += (_, result) => _tray.Update(result.Snapshot);
        // Built on first show only; MainWindow pulls _monitor.Latest on Loaded, so a late window is current.
        bool showWindow = !settings.StartMinimizedToTray || !_tray.IsCreated;
        if (showWindow) GetOrCreateWindow().Show();
        _monitor.Start();
        if (!showWindow) RequestTrim();
        _instance.Listen(() => Dispatcher.BeginInvoke(OpenWindow));
    }

    // The window asks for a trim when it is hidden and cancels it when it is shown again.
    internal void RequestTrim() { if (!IsExiting) (_trim ??= new(TrimDelay)).Request(); }
    internal void CancelTrim() => _trim?.Cancel();

    private void OpenWindow() { if (!IsExiting) GetOrCreateWindow().ShowFromTray(); }

    private MainWindow GetOrCreateWindow()
    {
        if (_window != null) return _window;
        _window = new MainWindow(_monitor!, _settings!, _settingsService, _tray!, _startup!);
        MainWindow = _window;
        return _window;
    }

    protected override void OnSessionEnding(SessionEndingCancelEventArgs e)
    {
        IsExiting = true;
        base.OnSessionEnding(e);
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _trim?.Cancel();
        _monitor?.Dispose();
        _tray?.Dispose();
        _instance?.Dispose();
        base.OnExit(e);
    }
}

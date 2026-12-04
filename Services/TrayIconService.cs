using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using H.NotifyIcon;
using H.NotifyIcon.Core;
using Microsoft.Win32;
using NetworkDownloadTray.Models;

namespace NetworkDownloadTray.Services;

public sealed class TrayIconService : ITrayIconService
{
    private readonly TaskbarIcon _icon;
    private readonly TrayIconCache _shown = new();
    private readonly Dispatcher _dispatcher = Dispatcher.CurrentDispatcher;
    private readonly DispatcherTimer _retry;
    private readonly Func<bool> _readLightTaskbar;
    private readonly Func<uint?> _readContrastColor;
    private uint? _contrastColor;
    private DownloadSpeedSnapshot? _lastSnapshot;
    private bool _lightTaskbar;
    private string? _lastTooltip;
    private int _lastSize;
    private bool _disposed;
    private DateTime _nextRetry;
    public bool IsCreated => !_disposed && _icon.IsCreated;
    public string? Error { get; private set; }
    public int PixelSize => _lastSize;
    internal TaskbarIcon NativeIcon => _icon;

    public TrayIconService(Action open, Action exit)
        : this(open, exit, TaskbarTheme.ReadIsLight, TaskbarTheme.ReadContrastColor) { }

    internal TrayIconService(Action open, Action exit, Func<bool> readLightTaskbar, Func<uint?>? readContrastColor = null)
    {
        _readLightTaskbar = readLightTaskbar;
        _readContrastColor = readContrastColor ?? (() => null);
        _lightTaskbar = readLightTaskbar();
        _contrastColor = _readContrastColor();
        var menu = new ContextMenu();
        // Bold marks the default action, the one a double-click runs.
        var openItem = new MenuItem { Header = "Open", FontWeight = FontWeights.Bold };
        openItem.Click += (_, _) => open();
        var exitItem = new MenuItem { Header = "Exit" };
        exitItem.Click += (_, _) => exit();
        menu.Items.Add(openItem); menu.Items.Add(new Separator()); menu.Items.Add(exitItem);
        _icon = new TaskbarIcon { ContextMenu = menu, ToolTipText = "Download: measuring..." };
        _icon.TrayLeftMouseDoubleClick += (_, _) => open();
        _icon.TrayIcon.MessageWindow.KeyboardEventReceived += (_, e) =>
        {
            if (e.KeyboardEvent == KeyboardEvent.KeySelect) open();
        };
        // These events can arrive while sampling is paused, so they redraw from the last snapshot.
        _icon.TrayIcon.MessageWindow.TaskbarCreated += OnShellChanged;
        SystemEvents.UserPreferenceChanged += OnUserPreferenceChanged;
        SystemEvents.DisplaySettingsChanged += OnShellChanged;
        _retry = new DispatcherTimer(DispatcherPriority.Background, _dispatcher) { Interval = TimeSpan.FromSeconds(5) };
        _retry.Tick += (_, _) => Redraw();
    }

    private void OnUserPreferenceChanged(object sender, UserPreferenceChangedEventArgs e) => OnShellChanged(sender, e);

    // SystemEvents fire on their own thread. Posting also lets the library finish its own TaskbarCreated handling.
    private void OnShellChanged(object? sender, EventArgs e) => _dispatcher.BeginInvoke(RefreshTheme);

    internal void RefreshTheme()
    {
        if (_disposed) return;
        _lightTaskbar = _readLightTaskbar();
        _contrastColor = _readContrastColor();
        Redraw();
    }

    private void Redraw()
    {
        if (_disposed || _lastSnapshot is null) return;
        Update(_lastSnapshot);
        if (_shown.IsDirty) _retry.Start();
    }

    // The full value (no 9999 clamp), cut to what the shell tooltip is given.
    internal static string Tooltip(DownloadSpeedSnapshot snapshot)
    {
        string speed = !snapshot.IsAvailable ? "Download: unavailable"
            : snapshot.IsMeasuring ? "Download: measuring..."
            : $"Download: {DownloadSpeedCalculator.FormatMegabits(snapshot.MegabitsPerSecond)} Mbps";
        string text = speed + "\n" + snapshot.AdapterDescription;
        return text[..Math.Min(120, text.Length)];
    }

    public void Update(DownloadSpeedSnapshot snapshot)
    {
        if (_disposed) return;
        _lastSnapshot = snapshot;
        try
        {
            int size = TrayIconSize.Read();
            string text = TrayIconRenderer.DisplayText(snapshot.MegabitsPerSecond, snapshot.IsMeasuring, snapshot.IsAvailable);
            _shown.Apply(text, size, _lightTaskbar, (t, s, light) =>
            {
                // H.NotifyIcon 2.4.1 owns Icon and disposes its previous value.
                _icon.Icon = TrayIconRenderer.Create(t, s, light, _contrastColor);
                _lastSize = s;
            }, _contrastColor);
            _retry.Stop();
            string fullTooltip = Tooltip(snapshot);
            // Each assignment is a Shell_NotifyIcon round trip; skip it when nothing changed.
            if (_lastTooltip != fullTooltip)
            {
                _icon.ToolTipText = fullTooltip;
                _lastTooltip = fullTooltip;
            }
            // Library handles TaskbarCreated. Retry if Explorer wasn't ready then.
            if (!_icon.IsCreated && DateTime.UtcNow >= _nextRetry)
            {
                _nextRetry = DateTime.UtcNow.AddSeconds(5);
                _icon.ForceCreate(enablesEfficiencyMode: false);
            }
            Error = _icon.IsCreated ? null : "Waiting for Windows tray";
        }
        catch (Exception ex)
        {
            _shown.Invalidate();
            _lastTooltip = null;
            Error = ex.Message;
            AppLog.Error("Update tray icon", ex);
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        SystemEvents.UserPreferenceChanged -= OnUserPreferenceChanged;
        SystemEvents.DisplaySettingsChanged -= OnShellChanged;
        _retry.Stop();
        _icon.Dispose();
    }
}

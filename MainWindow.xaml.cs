using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using NetworkDownloadTray.Models;
using NetworkDownloadTray.Services;
using NetworkDownloadTray.Services.Native;

namespace NetworkDownloadTray;

public partial class MainWindow : Window
{
    private const double DesignMinWidth = 800, DesignMinHeight = 650;
    // Below this client height the cards shrink; below the content minimum the window scrolls instead.
    private const double CompactBelow = 690, MinContentWithGrid = 500, MinContentWithoutGrid = 360;
    private const double ResizeBorderSlack = 16;
    private readonly DownloadMonitorService _monitor;
    private readonly ITrayIconService _tray;
    private readonly AppSettings _settings;
    private readonly SettingsService _settingsService;
    private readonly WindowsStartupService _startup;
    private readonly ObservableCollection<AdapterRow> _rows = new();
    private readonly ICollectionView _view;
    private DateTime _lastRefresh = DateTime.MinValue;
    private bool _loading = true;
    private bool _highContrast;
    private GridFocus? _pendingFocus;

    // Test seams: the grid throttle clock, the dialogs and the trim requests that follow the window state.
    internal Func<DateTime> UtcNow { get; set; } = () => DateTime.UtcNow;
    internal Action<string, string> ShowMessage { get; set; }
    internal IMemoryTrim? Trim { get; set; } = Application.Current as App;

    public MainWindow(DownloadMonitorService monitor, AppSettings settings, SettingsService settingsService,
        ITrayIconService tray, WindowsStartupService startup)
    {
        _monitor = monitor; _settings = settings; _settingsService = settingsService;
        _tray = tray; _startup = startup;
        // An empty caption means the plain dialog, shown without naming an owner.
        ShowMessage = (text, caption) => _ = caption.Length == 0 ? MessageBox.Show(text) : MessageBox.Show(this, text, caption);
        InitializeComponent();
        ApplyTheme(SystemParameters.HighContrast);
        SystemParameters.StaticPropertyChanged += SystemParametersChanged;
        _view = CollectionViewSource.GetDefaultView(_rows);
        _view.Filter = item => item is AdapterRow row && (AdapterFilterBox.SelectedIndex switch
        { 1 => row.Included, 2 => !row.Included, _ => true });
        AdapterGrid.ItemsSource = _view;
        AutoStartCheckBox.IsChecked = settings.AutoStartWithWindows;
        StartMinimizedCheckBox.IsChecked = settings.StartMinimizedToTray;
        DiagnosticsCheckBox.IsChecked = settings.ShowDiagnostics;
        DiagnosticsPanel.Visibility = settings.ShowDiagnostics ? Visibility.Visible : Visibility.Collapsed;
        var menu = new ContextMenu();
        foreach (var (header, mode, value) in new[]
            { ("_Include", "Include", (bool?)true), ("_Exclude", "Exclude", false), ("_Automatic", "Automatic", null) })
        {
            // Checkable so the current mode is shown and reported; PrepareContextMenu resets the marks.
            var item = new MenuItem { Header = header, Tag = mode, IsCheckable = true };
            item.Click += (_, _) => SetAdapterOverride(value);
            menu.Items.Add(item);
        }
        AdapterGrid.ContextMenu = menu;
        AdapterGrid.ContextMenuOpening += (_, e) => e.Handled = !PrepareContextMenu(e.OriginalSource, e.CursorLeft < 0);
        AdapterGrid.PreviewMouseRightButtonDown += (_, e) =>
        {
            if (RowOf(e.OriginalSource) is { } row) AdapterGrid.SelectedItem = row.Item;
        };
        AdapterGrid.PreviewKeyDown += Grid_PreviewKeyDown;
        CopyButton.PreviewKeyDown += (_, e) => EnterGridOnTab(e, ModifierKeys.None);
        AutoStartCheckBox.PreviewKeyDown += (_, e) => EnterGridOnTab(e, ModifierKeys.Shift);
        RootScroll.SizeChanged += (_, _) => ApplyHeight();
        _monitor.SpeedUpdated += MonitorSpeedUpdated;
        _monitor.DiagnosticsUpdated += MonitorDiagnosticsUpdated;
        Loaded += (_, _) => RefreshVisibleState();
        IsVisibleChanged += (_, _) => OnScreenStateChanged();
        _loading = false;
        UpdateStartupStatus();
    }

    // WPF keeps IsVisible true while minimized, so that state needs its own check.
    private bool IsOnScreen => IsVisible && WindowState != WindowState.Minimized;

    private void OnScreenStateChanged()
    {
        if (IsOnScreen) { Trim?.CancelTrim(); RefreshVisibleState(); }
        else Trim?.RequestTrim();
    }

    protected override void OnStateChanged(EventArgs e)
    {
        base.OnStateChanged(e);
        OnScreenStateChanged();
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        WindowApi.SetDarkTitleBar(this, !_highContrast);
        FitToCurrentMonitor(creating: true);
    }

    protected override void OnDpiChanged(DpiScale oldDpi, DpiScale newDpi)
    {
        base.OnDpiChanged(oldDpi, newDpi);
        // Posted: the window has not taken its new bounds yet.
        Dispatcher.BeginInvoke(() => FitToCurrentMonitor());
    }

    private void FitToCurrentMonitor(bool creating = false)
    {
        if (WindowApi.WorkArea(this) is { } work) FitToWorkArea(work, creating);
    }

    // The design size does not fit common scaled screens (1920x1080 at 150% leaves about 672 DIPs of height).
    internal void FitToWorkArea(Rect work, bool creating = false)
    {
        MinWidth = Math.Min(DesignMinWidth, work.Width);
        MinHeight = Math.Min(DesignMinHeight, work.Height);
        if (WindowState != WindowState.Normal) return;
        // A snapped or full-height window overhangs the work area by its invisible resize border: leave it alone.
        double slack = creating ? 0 : ResizeBorderSlack;
        // Only an oversized dimension changes; it then fills the work area, and the other keeps its position.
        if (Width > work.Width + slack) { Width = work.Width; Left = work.Left; }
        if (Height > work.Height + slack) { Height = work.Height; Top = work.Top; }
    }

    private void ApplyHeight()
    {
        double available = RootScroll.ActualHeight;
        if (available <= 0) return;
        bool compact = available < CompactBelow;
        RootGrid.Margin = new(compact ? 16 : 24);
        TitlePanel.Margin = new(0, 0, 0, compact ? 10 : 18);
        SpeedCard.Margin = new(0, 0, 0, compact ? 10 : 18);
        SpeedCard.Padding = new(compact ? 8 : 18);
        SpeedText.FontSize = compact ? 28 : 42;
        DiagnosticsPanel.Margin = new(0, 0, 0, compact ? 10 : 16);
        OptionsCard.Padding = compact ? new(12, 6, 12, 6) : new(14);
        OptionsCard.Margin = new(0, 0, 0, compact ? 10 : 14);
        AdapterGrid.RowHeight = compact ? 24 : 26;
        double minimum = _settings.ShowDiagnostics ? MinContentWithGrid : MinContentWithoutGrid;
        RootGrid.Height = Math.Max(available - RootGrid.Margin.Top - RootGrid.Margin.Bottom, minimum);
    }

    private void SystemParametersChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(SystemParameters.HighContrast))
            Dispatcher.BeginInvoke(() => ApplyTheme(SystemParameters.HighContrast));
    }

    internal void ApplyTheme(bool highContrast)
    {
        _highContrast = highContrast;
        string name = highContrast ? "HighContrast" : "Dark";
        var theme = new ResourceDictionary
        {
            Source = new($"/{typeof(MainWindow).Assembly.GetName().Name};component/Themes/{name}.xaml", UriKind.Relative)
        };
        Resources.MergedDictionaries.Clear();
        Resources.MergedDictionaries.Add(theme);
        WindowApi.SetDarkTitleBar(this, !highContrast);
    }

    private void RefreshVisibleState()
    {
        UpdateTrayStatus();
        _lastRefresh = DateTime.MinValue;
        if (_monitor.Latest is { } latest)
        {
            MonitorSpeedUpdated(this, latest.Snapshot);
            MonitorDiagnosticsUpdated(this, latest.Diagnostics);
        }
    }

    private void MonitorDiagnosticsUpdated(object? sender, IReadOnlyList<NetworkAdapterDiagnostic> diagnostics)
    {
        if (!IsOnScreen || !_settings.ShowDiagnostics || AdapterGrid.ContextMenu?.IsOpen == true ||
            UtcNow() - _lastRefresh < TimeSpan.FromSeconds(5)) return;
        _lastRefresh = UtcNow();
        var focus = CaptureGridFocus(); // before any row goes away
        var existing = _rows.ToDictionary(x => x.Id);
        var ids = diagnostics.Select(x => x.Id).ToHashSet();
        var gone = _rows.Where(x => !ids.Contains(x.Id)).ToArray();
        foreach (var row in gone) _rows.Remove(row);
        bool membershipChanged = gone.Length > 0;
        foreach (var data in diagnostics)
        {
            if (existing.TryGetValue(data.Id, out var row))
            {
                membershipChanged |= row.Included != data.Included;
                row.Apply(data);
            }
            else _rows.Add(new(data));
        }
        if (membershipChanged) RefreshView(focus);
        else UpdateEmptyState();
        AdapterCountText.Text = $"{diagnostics.Count(x => x.Included)} included / {diagnostics.Count} adapters";
    }

    private sealed record GridFocus(bool HasKeyboard, object? Item, DataGridColumn? Column, int Index);

    // A view refresh recreates every row, which would drop focus out of the grid.
    internal void RefreshView() => RefreshView(CaptureGridFocus());

    private void RefreshView(GridFocus? focus)
    {
        _view.Refresh();
        UpdateEmptyState();
        if (focus is not null) RestoreGridFocus(focus);
    }

    private GridFocus? CaptureGridFocus()
    {
        bool keyboard = AdapterGrid.IsKeyboardFocusWithin;
        if (!keyboard && _pendingFocus is not null) return _pendingFocus;
        // A hidden or inactive window has no keyboard focus, but its logical focus can still point into the grid.
        var element = keyboard ? Keyboard.FocusedElement : FocusManager.GetFocusedElement(this);
        if (!keyboard && !(element is Visual visual && AdapterGrid.IsAncestorOf(visual))) return null;
        var (item, column) = element is DataGridCell cell ? (cell.DataContext, cell.Column)
            : (AdapterGrid.CurrentCell.Item, AdapterGrid.CurrentCell.Column);
        return new(keyboard, item, column, AdapterGrid.Items.IndexOf(item));
    }

    private void RestoreGridFocus(GridFocus saved)
    {
        // Without keyboard focus, wait for it to come back: focusing a new cell now (even only logically)
        // makes WPF grab the Win32 focus.
        _pendingFocus = saved.HasKeyboard ? null : saved;
        if (!saved.HasKeyboard) return;
        IInputElement target = AdapterFilterBox;
        if (AdapterGrid.Items.Count > 0)
        {
            // A row that left the view hands its place to the nearest one.
            var row = saved.Item is AdapterRow old && _view.Contains(old) ? old
                : AdapterGrid.Items[Math.Clamp(saved.Index, 0, AdapterGrid.Items.Count - 1)];
            AdapterGrid.SelectedItem = row;
            target = (IInputElement?)RealizeCell(row, saved.Column ?? AdapterGrid.ColumnFromDisplayIndex(0)) ?? AdapterGrid;
        }
        target.Focus();
    }

    // False when nothing waits, or the user has meanwhile put the focus on another control.
    private bool ApplyPendingFocus()
    {
        if (_pendingFocus is not { } saved) return false;
        _pendingFocus = null;
        if (Keyboard.FocusedElement is Visual current && current != this && IsAncestorOf(current)) return false;
        RestoreGridFocus(saved with { HasKeyboard = true });
        return true;
    }

    protected override void OnGotKeyboardFocus(KeyboardFocusChangedEventArgs e)
    {
        base.OnGotKeyboardFocus(e);
        // Posted: WPF's own focus restore, or the click that activated the window, finishes first.
        if (_pendingFocus is not null) Dispatcher.BeginInvoke(() => { ApplyPendingFocus(); });
    }

    private DataGridCell? RealizeCell(object row, DataGridColumn column)
    {
        AdapterGrid.ScrollIntoView(row, column);
        AdapterGrid.UpdateLayout();
        AdapterGrid.CurrentCell = new(row, column);
        return column.GetCellContent(row)?.Parent as DataGridCell;
    }

    private void UpdateEmptyState()
    {
        EmptyText.Visibility = _view.IsEmpty ? Visibility.Visible : Visibility.Collapsed;
        if (!_view.IsEmpty) return;
        EmptyText.Text = _rows.Count == 0
            ? _monitor.Latest is null ? "Reading adapters..." : "No adapters to show. Press Refresh to read again."
            : AdapterFilterBox.SelectedIndex == 1
                ? "No included adapter. Choose All adapters, then right-click one to Include it."
                : "No excluded adapter.";
    }

    private DataGridRow? RowOf(object source) => source is DependencyObject element
        ? ItemsControl.ContainerFromElement(AdapterGrid, element) as DataGridRow : null;

    // False keeps the menu closed: a click on the header or on empty space must not act on an earlier selection.
    // From the keyboard the source is the focused cell, which Tab can reach without selecting its row.
    internal bool PrepareContextMenu(object source, bool fromKeyboard)
    {
        if (RowOf(source) is { } target) AdapterGrid.SelectedItem = target.Item;
        else if (!fromKeyboard) return false;
        if (AdapterGrid.SelectedItem is not AdapterRow row) return false;
        foreach (MenuItem item in AdapterGrid.ContextMenu!.Items) item.IsChecked = (string)item.Tag == row.SelectionMode;
        return true;
    }

    // The grid is read-only: Tab leaves it at once, arrow keys move between cells.
    private void Grid_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Tab) e.Handled = LeaveGrid(Keyboard.Modifiers.HasFlag(ModifierKeys.Shift));
    }

    // Explicit neighbours: directional traversal from a cell can stay inside the DataGrid.
    internal bool LeaveGrid(bool backwards) => backwards ? CopyButton.Focus() : AutoStartCheckBox.Focus();

    private void EnterGridOnTab(KeyEventArgs e, ModifierKeys modifiers)
    {
        if (e.Key == Key.Tab && Keyboard.Modifiers == modifiers) e.Handled = EnterGrid();
    }

    // Entry is explicit too: TabNavigation=Once remembers a cell that a view refresh has since thrown away.
    internal bool EnterGrid()
    {
        if (!AdapterGrid.IsVisible || AdapterGrid.Items.Count == 0) return false;
        var selected = AdapterGrid.SelectedItem;
        var column = (selected is null ? null : AdapterGrid.CurrentCell.Column) ?? AdapterGrid.ColumnFromDisplayIndex(0);
        return RealizeCell(selected ?? AdapterGrid.Items[0], column)?.Focus() == true;
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.Handled || e.Key != Key.Escape || AdapterFilterBox.IsDropDownOpen ||
            AdapterGrid.ContextMenu?.IsOpen == true) return;
        e.Handled = true;
        HideToTray();
    }

    // WPF also fires access keys for a bare letter, which would let a stray "x" exit the app. Require Alt.
    protected override void OnTextInput(TextCompositionEventArgs e)
    {
        base.OnTextInput(e);
        if (e.Text.Length > 0) e.Handled = true;
    }

    private bool SaveSettings()
    {
        try { _settingsService.Save(_settings); return true; }
        catch (Exception ex) when (ex is System.IO.IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            AppLog.Error("Save settings", ex);
            ShowMessage(ex.Message, "Could not save settings");
            return false;
        }
    }

    private void SetAdapterOverride(bool? included)
    {
        if (AdapterGrid.SelectedItem is not AdapterRow row) return;
        bool hadOverride = _settings.AdapterOverrides.TryGetValue(row.Id, out bool previous);
        if (included.HasValue) _settings.AdapterOverrides[row.Id] = included.Value;
        else _settings.AdapterOverrides.Remove(row.Id);
        if (!SaveSettings())
        {
            if (hadOverride) _settings.AdapterOverrides[row.Id] = previous;
            else _settings.AdapterOverrides.Remove(row.Id);
            return;
        }
        _monitor.ConfigureAdapters(_settings.AdapterOverrides);
        _lastRefresh = DateTime.MinValue;
        _ = _monitor.RefreshAsync();
    }

    private void Startup_Changed(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        try
        {
            _startup.SetEnabled(AutoStartCheckBox.IsChecked == true);
            _settings.AutoStartWithWindows = _startup.IsEnabled();
            SaveSettings();
        }
        catch (Exception ex) when (ex is InvalidOperationException or System.IO.IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            ShowMessage(ex.Message, "Could not change Windows startup");
            _loading = true;
            AutoStartCheckBox.IsChecked = _settings.AutoStartWithWindows;
            _loading = false;
        }
        UpdateStartupStatus();
    }

    private void UpdateStartupStatus()
    {
        try
        {
            string? command = _startup.RegisteredCommand;
            StartupPathText.Text = string.IsNullOrWhiteSpace(command) ? "Not registered for Windows sign-in"
                : _startup.IsThisCopy(command) ? $"Starts this copy at sign-in: {command}"
                : $"Registered for another copy (tick Start with Windows to use this one): {command}";
        }
        catch (Exception ex) { StartupPathText.Text = ex.Message; }
    }

    // Another copy may have rewritten the Run entry while this window was hidden.
    private void SyncStartup()
    {
        try
        {
            bool enabled = _startup.IsEnabled();
            _settings.AutoStartWithWindows = enabled;
            _loading = true; AutoStartCheckBox.IsChecked = enabled; _loading = false;
        }
        catch (Exception ex) { AppLog.Error("Read startup status", ex); }
        UpdateStartupStatus();
    }

    private void Minimized_Changed(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        bool previous = _settings.StartMinimizedToTray;
        _settings.StartMinimizedToTray = StartMinimizedCheckBox.IsChecked == true;
        if (!SaveSettings())
        {
            _settings.StartMinimizedToTray = previous;
            _loading = true; StartMinimizedCheckBox.IsChecked = previous; _loading = false;
        }
    }

    private void Diagnostics_Changed(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        bool previous = _settings.ShowDiagnostics;
        _settings.ShowDiagnostics = DiagnosticsCheckBox.IsChecked == true;
        if (!SaveSettings())
        {
            _settings.ShowDiagnostics = previous;
            _loading = true; DiagnosticsCheckBox.IsChecked = previous; _loading = false;
        }
        DiagnosticsPanel.Visibility = _settings.ShowDiagnostics ? Visibility.Visible : Visibility.Collapsed;
        ApplyHeight();
        RefreshVisibleState();
    }

    private void Filter_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (!_loading) RefreshView();
    }

    private async void Refresh_Click(object sender, RoutedEventArgs e)
    {
        await _monitor.RefreshAllAsync();
        RefreshVisibleState();
    }

    private void CopyAdapter_Click(object sender, RoutedEventArgs e)
    {
        if (AdapterGrid.SelectedItem is not AdapterRow row) return;
        try { Clipboard.SetText($"{row.Id}\n{row.Name}\n{row.Description}\n{row.Type} / {row.Status}\nMode: {row.SelectionMode}\n{row.ExclusionReason}"); }
        catch (System.Runtime.InteropServices.COMException ex) { ShowMessage(ex.Message, "Clipboard busy"); }
    }

    private void MonitorSpeedUpdated(object? sender, DownloadSpeedSnapshot snapshot)
    {
        if (!IsOnScreen) return;
        SpeedText.Text = snapshot.IsMeasuring ? "Measuring..." : snapshot.IsAvailable
            ? $"{DownloadSpeedCalculator.FormatMegabits(snapshot.MegabitsPerSecond)} Mbps" : "Unavailable";
        bool noAdapter = !snapshot.IsAvailable && snapshot.AdapterDescription == NetworkSpeedReader.NoIncludedAdapter;
        AdapterText.Text = !noAdapter ? snapshot.AdapterDescription
            : snapshot.AdapterDescription + (_settings.ShowDiagnostics
                ? " - right-click an adapter to Include it"
                : " - turn on Show adapter diagnostics, then right-click an adapter to Include it");
        if (snapshot.IsMeasuring) SetBadge("MEASURING", "Measuring");
        else if (snapshot.IsAvailable) SetBadge("LIVE", "Live");
        else if (noAdapter) SetBadge("NO ADAPTER", "NoAdapter");
        else SetBadge("OFFLINE", "Offline");
        UpdateTrayStatus();
    }

    private void SetBadge(string text, string brush)
    {
        if (LiveText.Text == text) return;
        LiveText.Text = text;
        LiveBadge.SetResourceReference(Border.BackgroundProperty, brush + "BadgeBrush");
        LiveText.SetResourceReference(TextBlock.ForegroundProperty, brush + "BadgeTextBrush");
        UIElementAutomationPeer.FromElement(LiveText)?.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);
    }

    private void UpdateTrayStatus() => TrayStatusText.Text = _tray.IsCreated
        ? $"Tray ready · {_tray.PixelSize}px" : _tray.Error ?? "Waiting for tray";

    private void MinimizeToTray_Click(object sender, RoutedEventArgs e) => HideToTray();

    // Used by the button, Esc and the X button alike: never hide a window that nothing can bring back.
    private void HideToTray()
    {
        if (_tray.IsCreated) Hide();
        else ShowMessage("Tray is unavailable. The window will stay open so you can control the app.", string.Empty);
    }

    public void ShowFromTray()
    {
        Show();
        if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
        Activate();
        if (!ApplyPendingFocus() && (!IsKeyboardFocusWithin || Keyboard.FocusedElement == this))
        {
            // Return to the control that had focus before the window was hidden.
            if (FocusManager.GetFocusedElement(this) is { } last && last != this) Keyboard.Focus(last);
            else Focus();
        }
        FitToCurrentMonitor();
        SyncStartup();
        RefreshVisibleState();
    }

    private void Exit_Click(object sender, RoutedEventArgs e)
    {
        if (Application.Current is App app) app.ShutdownApplication();
        else Application.Current?.Shutdown();
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        if (Application.Current is App app && app.IsExiting) { base.OnClosing(e); return; }
        e.Cancel = true;
        HideToTray();
    }

    protected override void OnClosed(EventArgs e)
    {
        SystemParameters.StaticPropertyChanged -= SystemParametersChanged;
        _monitor.SpeedUpdated -= MonitorSpeedUpdated;
        _monitor.DiagnosticsUpdated -= MonitorDiagnosticsUpdated;
        base.OnClosed(e);
    }
}

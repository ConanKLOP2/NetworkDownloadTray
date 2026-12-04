using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using NetworkDownloadTray.Models;
using NetworkDownloadTray.Services;

namespace NetworkDownloadTray.Tests;

public partial class DesktopIntegrationTests
{
    private const string ThisExe = @"C:\Apps\NetworkDownloadTray.exe";

    private sealed class TrimLog : IMemoryTrim
    {
        public readonly List<string> Calls = [];
        public void RequestTrim() => Calls.Add("request");
        public void CancelTrim() => Calls.Add("cancel");
    }

    // Freezes the grid throttle clock (so machine speed cannot decide when rows refresh) and turns any dialog, which
    // would block the test forever, into a failure.
    private static void Isolate(MainWindow window)
    {
        var now = DateTime.UtcNow;
        window.UtcNow = () => now;
        window.ShowMessage = (text, caption) => throw new InvalidOperationException($"Unexpected dialog: {caption}: {text}");
    }

    private static async Task Until(Func<bool> condition, string message)
    {
        var elapsed = System.Diagnostics.Stopwatch.StartNew();
        while (!condition() && elapsed.Elapsed < TimeSpan.FromSeconds(60)) await Task.Delay(20);
        Assert.True(condition(), message);
    }

    private static void Click(MainWindow window, string name) => Named<Button>(window, name)
        .RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));

    private static string TempSettingsPath() =>
        Path.Combine(Path.GetTempPath(), "NetworkDownloadTrayTest-" + Guid.NewGuid() + ".json");

    private static void AssertGridColumnInvariants(MainWindow window)
    {
        var grid = Named<DataGrid>(window, "AdapterGrid");
        Assert.False(grid.EnableColumnVirtualization);
        var fixedColumns = grid.Columns.Where(x => !x.Width.IsStar).ToList();
        Assert.Equal(6, fixedColumns.Count);
        foreach (var column in fixedColumns)
        {
            Assert.True(column.Width.IsAbsolute, $"{column.Header}");
            Assert.True(column.MinWidth == column.Width.Value, $"{column.Header}: MinWidth {column.MinWidth}, Width {column.Width.Value}");
        }
        Assert.All(grid.Columns.Where(x => x.Width.IsStar), x => Assert.True(x.MinWidth >= 190, $"{x.Header}"));
    }

    private static void AssertThemeBrushKeys()
    {
        static ResourceDictionary Load(string name) => new()
        {
            Source = new($"/{typeof(MainWindow).Assembly.GetName().Name};component/Themes/{name}.xaml", UriKind.Relative)
        };
        static List<string> BrushKeys(ResourceDictionary theme) => theme.Keys.OfType<string>()
            .Where(x => theme[x] is Brush).Order(StringComparer.Ordinal).ToList();
        // Used only by the control styles, which exist only in the dark theme.
        string[] darkOnly = ["ControlBrush", "PopupBrush", "ThumbBrush"];
        var dark = BrushKeys(Load("Dark"));
        var highContrast = BrushKeys(Load("HighContrast"));
        Assert.All(darkOnly, x => Assert.Contains(x, dark));
        Assert.Equal(dark.Except(darkOnly), highContrast);
        foreach (var badge in new[] { "Measuring", "Live", "NoAdapter", "Offline" })
        {
            Assert.Contains(badge + "BadgeBrush", highContrast);
            Assert.Contains(badge + "BadgeTextBrush", highContrast);
        }
    }

    // Include/Exclude/Automatic and the three checkboxes: saved, applied, and rolled back when saving fails.
    private static async Task AssertSettingsInteractions(DownloadMonitorService monitor, Action tick)
    {
        string path = TempSettingsPath();
        var settings = new AppSettings();
        var store = new Store { Writable = true };
        var window = new MainWindow(monitor, settings, new SettingsService(path), new TestTray(),
            new WindowsStartupService(store, () => ThisExe, _ => true));
        Isolate(window);
        var messages = new List<string>();
        window.ShowMessage = (_, caption) => messages.Add(caption);
        AppSettings Saved() => new SettingsService(path).Load();
        async Task Sample() { tick(); await monitor.RefreshAllAsync(); }
        // A directory where the file belongs makes every save fail.
        void BreakSaving() { File.Delete(path); Directory.CreateDirectory(path); }
        void RepairSaving() => Directory.Delete(path);

        try
        {
            monitor.ConfigureAdapters(settings.AdapterOverrides);
            window.ShowFromTray();
            await Sample();
            var grid = Named<DataGrid>(window, "AdapterGrid");
            AdapterRow Row() => grid.Items.Cast<AdapterRow>().Single(x => x.Id == "virtual-id");
            void Choose(string mode)
            {
                grid.SelectedItem = Row();
                grid.ContextMenu!.Items.Cast<MenuItem>().Single(x => (string)x.Tag == mode)
                    .RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            }
            // The click itself must reconfigure the monitor, read again and update the row: no sample is forced here.
            async Task Applied(string mode, bool included)
            {
                await Until(() => Row().SelectionMode == mode && Row().Included == included, $"{mode} was not applied");
                await monitor.RefreshAllAsync();
            }
            Assert.Equal(("Automatic", false), (Row().SelectionMode, Row().Included));

            tick();
            Choose("Include");
            Assert.True(settings.AdapterOverrides["virtual-id"]);
            Assert.True(Saved().AdapterOverrides["virtual-id"]);
            await Applied("Include", true);
            tick();
            Choose("Exclude");
            Assert.False(settings.AdapterOverrides["virtual-id"]);
            Assert.False(Saved().AdapterOverrides["virtual-id"]);
            await Applied("Exclude", false);
            tick();
            Choose("Automatic");
            Assert.Empty(settings.AdapterOverrides);
            Assert.Empty(Saved().AdapterOverrides);
            await Applied("Automatic", false);
            Assert.Empty(messages);

            // Failed save with no earlier override: nothing is left behind in memory or in the monitor.
            BreakSaving();
            Choose("Include");
            Assert.Equal(["Could not save settings"], messages);
            Assert.Empty(settings.AdapterOverrides);
            await Sample();
            window.ShowFromTray();
            Assert.Equal("Automatic", Row().SelectionMode);
            RepairSaving();

            // Failed save with an earlier override: that value comes back.
            tick();
            Choose("Exclude");
            await Applied("Exclude", false);
            BreakSaving();
            messages.Clear();
            Choose("Include");
            Assert.False(settings.AdapterOverrides["virtual-id"]);
            Choose("Automatic");
            Assert.False(settings.AdapterOverrides["virtual-id"]);
            Assert.Equal(2, messages.Count);
            await Sample();
            window.ShowFromTray();
            Assert.Equal("Exclude", Row().SelectionMode);
            RepairSaving();
            messages.Clear();

            // Start with Windows.
            var autoStart = Named<CheckBox>(window, "AutoStartCheckBox");
            var startupText = Named<TextBlock>(window, "StartupPathText");
            autoStart.IsChecked = true;
            Assert.Equal($"\"{ThisExe}\"", store.Command);
            Assert.True(settings.AutoStartWithWindows);
            Assert.True(Saved().AutoStartWithWindows);
            Assert.StartsWith("Starts this copy at sign-in", startupText.Text);
            autoStart.IsChecked = false;
            Assert.Null(store.Command);
            Assert.False(Saved().AutoStartWithWindows);
            Assert.Equal("Not registered for Windows sign-in", startupText.Text);
            store.Writable = false;
            int writes = store.Writes;
            autoStart.IsChecked = true;
            Assert.Equal(["Could not change Windows startup"], messages);
            Assert.False(autoStart.IsChecked);
            Assert.False(settings.AutoStartWithWindows);
            Assert.Equal(writes + 1, store.Writes); // putting the box back must not write again
            messages.Clear();

            // Another copy rewrites the entry while the window is hidden: showing it only reads.
            window.Hide();
            store.Command = @"""C:\Other\NetworkDownloadTray.exe""";
            window.ShowFromTray();
            Assert.False(autoStart.IsChecked);
            Assert.StartsWith("Registered for another copy", startupText.Text);
            window.Hide();
            store.Command = $"\"{ThisExe}\"";
            writes = store.Writes;
            window.ShowFromTray();
            Assert.True(autoStart.IsChecked);
            Assert.True(settings.AutoStartWithWindows);
            Assert.StartsWith("Starts this copy at sign-in", startupText.Text);
            Assert.Equal(writes, store.Writes);
            Assert.Empty(messages);

            // Start minimized.
            var minimized = Named<CheckBox>(window, "StartMinimizedCheckBox");
            minimized.IsChecked = true;
            Assert.True(settings.StartMinimizedToTray);
            Assert.True(Saved().StartMinimizedToTray);
            minimized.IsChecked = false;
            Assert.False(Saved().StartMinimizedToTray);
            BreakSaving();
            minimized.IsChecked = true;
            Assert.Equal(["Could not save settings"], messages); // once: the rollback must not save again
            Assert.False(settings.StartMinimizedToTray);
            Assert.False(minimized.IsChecked);
            RepairSaving();
            messages.Clear();

            // Show adapter diagnostics.
            var diagnostics = Named<CheckBox>(window, "DiagnosticsCheckBox");
            var panel = Named<Grid>(window, "DiagnosticsPanel");
            diagnostics.IsChecked = false;
            Assert.False(settings.ShowDiagnostics);
            Assert.False(Saved().ShowDiagnostics);
            Assert.Equal(Visibility.Collapsed, panel.Visibility);
            diagnostics.IsChecked = true;
            Assert.True(Saved().ShowDiagnostics);
            Assert.Equal(Visibility.Visible, panel.Visibility);
            BreakSaving();
            diagnostics.IsChecked = false;
            Assert.Equal(["Could not save settings"], messages);
            Assert.True(settings.ShowDiagnostics);
            Assert.True(diagnostics.IsChecked);
            Assert.Equal(Visibility.Visible, panel.Visibility);
        }
        finally
        {
            window.Hide();
            if (Directory.Exists(path)) Directory.Delete(path);
            File.Delete(path);
        }
    }

    private static async Task AssertWindowStates(DownloadMonitorService monitor, Provider provider, Action tick)
    {
        string path = TempSettingsPath();
        async Task Sample() { tick(); await monitor.RefreshAllAsync(); }
        monitor.ConfigureAdapters(new Dictionary<string, bool>());
        await Sample();

        var tray = new TestTray();
        var window = new MainWindow(monitor, new AppSettings(), new SettingsService(path), tray,
            new WindowsStartupService(new Store()));
        Isolate(window);
        var now = DateTime.UtcNow;
        window.UtcNow = () => now;
        var messages = new List<(string Text, string Caption)>();
        window.ShowMessage = (text, caption) => messages.Add((text, caption));
        var trim = new TrimLog();
        window.Trim = trim;

        // The memory trim follows whether the window is on screen.
        void Expect(string call, Action change)
        {
            trim.Calls.Clear();
            change();
            Assert.NotEmpty(trim.Calls);
            Assert.All(trim.Calls, x => Assert.Equal(call, x));
        }
        Expect("cancel", window.ShowFromTray);
        Expect("request", () => window.WindowState = WindowState.Minimized);
        Expect("cancel", () => window.WindowState = WindowState.Normal);
        Expect("request", () => Click(window, "TrayButton"));
        Expect("cancel", window.ShowFromTray);

        // The grid refreshes at most every 5 s, and not under an open context menu.
        await Sample();
        var grid = Named<DataGrid>(window, "AdapterGrid");
        AdapterRow Row() => grid.Items.Cast<AdapterRow>().Single(x => x.Id == "virtual-id");
        window.ShowFromTray(); // applies the latest sample and starts a throttle period
        Assert.False(Row().Included);
        monitor.ConfigureAdapters(new Dictionary<string, bool> { ["virtual-id"] = true });
        await Sample();
        now += TimeSpan.FromSeconds(4.9);
        await Sample();
        Assert.False(Row().Included);
        now += TimeSpan.FromSeconds(0.1);
        await Sample();
        Assert.True(Row().Included);
        grid.ContextMenu!.IsOpen = true;
        monitor.ConfigureAdapters(new Dictionary<string, bool>());
        now += TimeSpan.FromSeconds(60);
        await Sample();
        Assert.True(grid.ContextMenu.IsOpen);
        Assert.True(Row().Included);
        grid.ContextMenu.IsOpen = false;
        await Sample();
        Assert.False(Row().Included);

        // OFFLINE and MEASURING badges.
        var badge = Named<Border>(window, "LiveBadge");
        var live = Named<TextBlock>(window, "LiveText");
        var speed = Named<TextBlock>(window, "SpeedText");
        void ExpectBadge(string text, string brush)
        {
            Assert.Equal(text, live.Text);
            Assert.Same(window.FindResource(brush + "BadgeBrush"), badge.Background);
            Assert.Same(window.FindResource(brush + "BadgeTextBrush"), live.Foreground);
        }
        provider.Fail = true;
        now += TimeSpan.FromSeconds(60);
        await Sample();
        ExpectBadge("OFFLINE", "Offline");
        Assert.Equal("Unavailable", speed.Text);
        Assert.Empty(grid.Items);
        Assert.Equal("No adapters to show. Press Refresh to read again.", Named<TextBlock>(window, "EmptyText").Text);
        provider.Fail = false;
        await Sample();
        ExpectBadge("MEASURING", "Measuring");
        Assert.Equal("Measuring...", speed.Text);
        await Sample();
        ExpectBadge("LIVE", "Live");

        // Without a tray icon nothing could bring the window back, so no way of hiding it may work.
        tray.IsCreated = false;
        tray.Error = "Tray broken (test)";
        window.ShowFromTray();
        Assert.Equal("Tray broken (test)", Named<TextBlock>(window, "TrayStatusText").Text);
        Press(window, Key.Escape);
        Assert.True(window.IsVisible);
        Click(window, "TrayButton");
        Assert.True(window.IsVisible);
        window.Close();
        Assert.True(window.IsVisible);
        Assert.Equal(3, messages.Count);
        Assert.All(messages, x => Assert.StartsWith("Tray is unavailable", x.Text));
        Assert.All(messages, x => Assert.Empty(x.Caption));
        tray.IsCreated = true;
        window.Close();
        Assert.False(window.IsVisible);
        Assert.Equal(3, messages.Count);

        // A window saved with diagnostics off starts without them and says how to reach the Include command.
        var plain = new MainWindow(monitor, new AppSettings { ShowDiagnostics = false, StartMinimizedToTray = true },
            new SettingsService(path), tray, new WindowsStartupService(new Store()));
        Isolate(plain);
        monitor.ConfigureAdapters(new Dictionary<string, bool> { ["wifi-id"] = false });
        await Sample();
        plain.ShowFromTray();
        Assert.False(Named<CheckBox>(plain, "DiagnosticsCheckBox").IsChecked);
        Assert.True(Named<CheckBox>(plain, "StartMinimizedCheckBox").IsChecked);
        Assert.Equal(Visibility.Collapsed, Named<Grid>(plain, "DiagnosticsPanel").Visibility);
        Assert.Empty(Named<DataGrid>(plain, "AdapterGrid").Items);
        Assert.Equal("No included adapter - turn on Show adapter diagnostics, then right-click an adapter to Include it",
            Named<TextBlock>(plain, "AdapterText").Text);
        plain.Hide();
    }
}

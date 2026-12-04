using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.NetworkInformation;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using NetworkDownloadTray.Models;
using NetworkDownloadTray.Services;

namespace NetworkDownloadTray.Tests;

public partial class DesktopIntegrationTests
{
    private sealed class TestTray : ITrayIconService
    {
        public bool IsCreated { get; set; } = true;
        public string? Error { get; set; }
        public int PixelSize => 16;
        public void Update(DownloadSpeedSnapshot snapshot) { }
        public void Dispose() { }
    }
    [DllImport("user32.dll")]
    private static extern IntPtr SetFocus(IntPtr window);
    [DllImport("user32.dll")]
    private static extern bool SetKeyboardState(byte[] state);

    // In-memory stand-in for the Run value. Writes are refused unless a test section allows them.
    private sealed class Store : IStartupStore
    {
        public string? Command;
        public bool Writable;
        public int Writes;
        public string? Read() => Command;
        public void Write(string? command)
        {
            Writes++;
            if (!Writable) throw new UnauthorizedAccessException("Smoke test must not change startup.");
            Command = command;
        }
    }
    private sealed class Provider : INetworkStatisticsProvider
    {
        public long Bytes = 1_000_000;
        public bool Fail;
        public IReadOnlyList<AdapterStatistics> Read() => Fail ? throw new NetworkInformationException() :
        [
            new("wifi-id", "Wi-Fi", "Intel Wireless (test)", NetworkInterfaceType.Wireless80211, OperationalStatus.Up, Bytes),
            new("virtual-id", "vEthernet", "Hyper-V Virtual Ethernet", NetworkInterfaceType.Ethernet, OperationalStatus.Up, Bytes),
            new("ethernet-id", "Ethernet", "Intel Ethernet (test)", NetworkInterfaceType.Ethernet, OperationalStatus.Down, 0)
        ];
    }

    private static void Press(Window window, Key key) => ((UIElement)(Keyboard.FocusedElement ?? window)).RaiseEvent(
        new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(window)!, 0, key) { RoutedEvent = Keyboard.KeyDownEvent });

    private static T Named<T>(Window window, string name) => (T)window.FindName(name);

    private static DataGridCell FocusCell(DataGrid grid, int row, int column)
    {
        grid.SelectedIndex = row;
        grid.CurrentCell = new(grid.Items[row], grid.Columns[column]);
        grid.UpdateLayout();
        var cell = (DataGridCell)grid.Columns[column].GetCellContent(grid.Items[row]).Parent;
        Assert.True(cell.Focus());
        return cell;
    }

    private static void AssertWindowBehaviour(MainWindow window)
    {
        var grid = Named<DataGrid>(window, "AdapterGrid");
        var filter = Named<ComboBox>(window, "AdapterFilterBox");
        Assert.Equal("LIVE", Named<TextBlock>(window, "LiveText").Text);

        // Accessible names and mnemonics.
        Assert.Equal("Adapters", AutomationProperties.GetName(grid));
        Assert.Equal("Adapter filter", AutomationProperties.GetName(filter));
        var items = UIElementAutomationPeer.CreatePeerForElement(grid).GetChildren()
            .Where(x => x.GetAutomationControlType() == AutomationControlType.DataItem).Select(x => x.GetName()).ToList();
        Assert.Contains("Wi-Fi, included, Up", items);
        Assert.DoesNotContain(items, x => x.Contains("AdapterRow"));
        foreach (var key in new[] { "F", "R", "C", "W", "M", "D", "T", "X" })
            Assert.True(AccessKeyManager.IsKeyRegistered(PresentationSource.FromVisual(window), key), key);
        var typed = new TextCompositionEventArgs(Keyboard.PrimaryDevice, new TextComposition(InputManager.Current, window, "x"))
        { RoutedEvent = TextCompositionManager.TextInputEvent };
        window.RaiseEvent(typed);
        Assert.True(typed.Handled);

        // Context menu: marks the current mode, stays closed away from rows.
        grid.SelectedIndex = -1;
        Assert.False(window.PrepareContextMenu(grid, false));
        Assert.False(window.PrepareContextMenu(grid, true));
        grid.SelectedIndex = 0;
        Assert.False(window.PrepareContextMenu(grid, false));
        Assert.True(window.PrepareContextMenu(grid, true));
        Assert.Equal([false, false, true], grid.ContextMenu!.Items.Cast<MenuItem>().Select(x => x.IsChecked));

        // A view refresh keeps keyboard focus on the same cell, and Tab leaves the grid in one step.
        FocusCell(grid, 1, 2);
        window.RefreshView();
        Assert.True(grid.IsKeyboardFocusWithin);
        Assert.Equal(1, grid.SelectedIndex);
        Assert.Same(grid.Columns[2], grid.CurrentCell.Column);
        FocusCell(grid, 1, 2);
        Assert.True(PreviewTab(window, (UIElement)Keyboard.FocusedElement, shift: false));
        Assert.Same(Named<CheckBox>(window, "AutoStartCheckBox"), Keyboard.FocusedElement);
        // Tabbing back in lands inside the grid, and Shift+Tab leaves it backwards in one step.
        Assert.True(Named<CheckBox>(window, "AutoStartCheckBox").MoveFocus(new TraversalRequest(FocusNavigationDirection.Previous)));
        Assert.True(grid.IsKeyboardFocusWithin);
        Assert.True(window.LeaveGrid(true));
        Assert.Same(Named<Button>(window, "CopyButton"), Keyboard.FocusedElement);
        Assert.True(Named<Button>(window, "CopyButton").MoveFocus(new TraversalRequest(FocusNavigationDirection.Next)));
        Assert.True(grid.IsKeyboardFocusWithin);

        // Esc hides to tray; filter and sort survive hide/reopen; an empty view explains itself.
        grid.Columns[1].SortDirection = System.ComponentModel.ListSortDirection.Descending;
        grid.Items.SortDescriptions.Add(new("Name", System.ComponentModel.ListSortDirection.Descending));
        filter.SelectedIndex = 2;
        Assert.Equal(2, grid.Items.Count);
        FocusCell(grid, 0, 1);
        Press(window, Key.Escape);
        Assert.False(window.IsVisible);
        window.ShowFromTray();
        Assert.True(window.IsVisible);
        Assert.Equal(2, filter.SelectedIndex);
        Assert.Equal(2, grid.Items.Count);
        Assert.Equal("vEthernet", ((NetworkDownloadTray.Models.AdapterRow)grid.Items[0]).Name);
        Assert.Equal(System.ComponentModel.ListSortDirection.Descending, grid.Columns[1].SortDirection);
        filter.IsDropDownOpen = true;
        Press(window, Key.Escape);
        Assert.True(window.IsVisible);
        filter.IsDropDownOpen = false;
        filter.SelectedIndex = 0;
        Assert.Equal(Visibility.Collapsed, Named<TextBlock>(window, "EmptyText").Visibility);
        Assert.Equal("Not registered for Windows sign-in", Named<TextBlock>(window, "StartupPathText").Text);

        // A work area smaller than the design size shrinks the window; short windows scroll instead of losing the grid.
        window.FitToWorkArea(new Rect(0, 0, 700, 420));
        window.UpdateLayout();
        Assert.Equal(420, window.Height);
        Assert.Equal(420, window.MinHeight);
        Assert.Equal(700, window.Width);
        var scroll = Named<ScrollViewer>(window, "RootScroll");
        Assert.True(scroll.ScrollableHeight > 0);
        Assert.True(grid.ActualHeight >= 100, grid.ActualHeight.ToString());
        window.FitToWorkArea(new Rect(0, 0, 3000, 2000));
        Assert.Equal(650, window.MinHeight);
        // A snapped window overhangs by its invisible resize border and is left alone, except when first created.
        // The sizes stay small: Windows limits a window to the real screen, which is only 768 px high on CI.
        var work = new Rect(-20000, 0, 900, 600);
        window.Left = -20007; window.Top = 0; window.Width = 814; window.Height = 607;
        window.FitToWorkArea(work);
        Assert.Equal((-20007d, 0d, 814d, 607d), (window.Left, window.Top, window.Width, window.Height));
        window.Height = 700;
        window.FitToWorkArea(work);
        Assert.Equal((-20007d, 0d, 814d, 600d), (window.Left, window.Top, window.Width, window.Height));
        window.Height = 607;
        window.FitToWorkArea(work, creating: true);
        Assert.Equal(600, window.Height);
        window.FitToWorkArea(new Rect(0, 0, 3000, 2000));
        window.Width = 800; window.Height = 650;
        window.UpdateLayout();
        Assert.Equal(24, grid.RowHeight);
        Assert.Equal(0, scroll.ScrollableHeight);
        Assert.True(grid.ActualHeight >= 200, grid.ActualHeight.ToString());
        window.Width = 1100; window.Height = 760;
        window.UpdateLayout();

        // High Contrast drops the custom control styles and takes system colours.
        window.ApplyTheme(true);
        window.UpdateLayout();
        Assert.Null(window.TryFindResource("PrimaryButton"));
        Assert.Equal(SystemColors.WindowColor, ((System.Windows.Media.SolidColorBrush)window.Background).Color);
        window.ApplyTheme(false);
        Assert.NotNull(window.TryFindResource("PrimaryButton"));
    }

    // Tab with the modifier state forced for this thread only.
    private static bool PreviewTab(Window window, UIElement from, bool shift)
    {
        Assert.True(from.Focus());
        var state = new byte[256];
        if (shift) state[0x10] = state[0xA0] = 0x80;
        SetKeyboardState(state);
        try
        {
            var tab = new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(window)!, 0, Key.Tab) { RoutedEvent = Keyboard.PreviewKeyDownEvent };
            from.RaiseEvent(tab);
            return tab.Handled;
        }
        finally { SetKeyboardState(new byte[256]); }
    }

    private static string FocusedAdapter() => ((AdapterRow)Assert.IsType<DataGridCell>(Keyboard.FocusedElement).DataContext).Name;

    private static async System.Threading.Tasks.Task AssertFocusSurvivesMembershipChanges(MainWindow window,
        DownloadMonitorService monitor, Action tick)
    {
        var grid = Named<DataGrid>(window, "AdapterGrid");
        var filter = Named<ComboBox>(window, "AdapterFilterBox");
        var copy = Named<Button>(window, "CopyButton");
        var autoStart = Named<CheckBox>(window, "AutoStartCheckBox");
        async System.Threading.Tasks.Task Override(Dictionary<string, bool> overrides)
        {
            monitor.ConfigureAdapters(overrides);
            tick();
            // RefreshAll waits out a read in progress; RefreshAsync would silently skip this one.
            await monitor.RefreshAllAsync();
        }

        // Both ways into the grid still work after view refreshes have recreated its cells.
        filter.SelectedIndex = 1;
        filter.SelectedIndex = 0;
        window.RefreshView();
        grid.SelectedIndex = -1;
        Assert.True(PreviewTab(window, autoStart, shift: true));
        Assert.True(grid.IsKeyboardFocusWithin);
        Assert.Same(grid.Columns[0], Assert.IsType<DataGridCell>(Keyboard.FocusedElement).Column);
        window.RefreshView();
        Assert.True(PreviewTab(window, copy, shift: false));
        Assert.True(grid.IsKeyboardFocusWithin);
        Assert.False(PreviewTab(window, copy, shift: true));

        // A focused but unselected cell still gets the keyboard context menu.
        var focused = FocusCell(grid, 1, 0);
        grid.SelectedIndex = -1;
        Assert.True(window.PrepareContextMenu(focused, true));
        Assert.Same(focused.DataContext, grid.SelectedItem);

        // Membership changes while the window is hidden.
        FocusCell(grid, 0, 2);
        string name = FocusedAdapter();
        Press(window, Key.Escape);
        Assert.False(window.IsVisible);
        await Override(new() { ["virtual-id"] = true });
        window.ShowFromTray();
        Assert.True(grid.IsKeyboardFocusWithin);
        Assert.Equal(name, FocusedAdapter());
        Assert.Same(grid.Columns[2], Assert.IsType<DataGridCell>(Keyboard.FocusedElement).Column);

        // ... and while it is visible but another window has the Win32 focus.
        var handle = ((System.Windows.Interop.HwndSource)PresentationSource.FromVisual(window)!).Handle;
        SetFocus(IntPtr.Zero);
        Assert.False(grid.IsKeyboardFocusWithin);
        await Override(new());
        // The Refresh button applies the change at once, without waiting out the 5 s grid throttle.
        var changed = grid.Items.Cast<AdapterRow>().Single(x => x.Name == "vEthernet");
        Assert.True(changed.Included); // the throttle clock stands still, so only the button can apply the change
        Click(window, "RefreshButton");
        await Until(() => !changed.Included, "Refresh did not apply the override change");
        await monitor.RefreshAllAsync(); // lets the button's own read finish before the next step
        Assert.Null(Keyboard.FocusedElement); // the view refresh must not take the focus back
        SetFocus(handle);
        await Dispatcher.Yield(DispatcherPriority.Background);
        Assert.True(grid.IsKeyboardFocusWithin);
        Assert.Equal(name, FocusedAdapter());

        // The focused row leaving the view hands focus to its neighbour, an emptied view to the filter.
        filter.SelectedIndex = 2;
        FocusCell(grid, 0, 1);
        Assert.Equal("vEthernet", FocusedAdapter());
        await Override(new() { ["virtual-id"] = true });
        window.ShowFromTray();
        Assert.Equal("Ethernet", FocusedAdapter());
        Assert.Same(grid.Columns[1], Assert.IsType<DataGridCell>(Keyboard.FocusedElement).Column);
        await Override(new());
        window.ShowFromTray();
        filter.SelectedIndex = 1;
        FocusCell(grid, 0, 1);
        await Override(new() { ["wifi-id"] = false });
        window.ShowFromTray();
        Assert.Empty(grid.Items);
        Assert.Same(filter, Keyboard.FocusedElement);
        Assert.False(PreviewTab(window, copy, shift: false));
        await Override(new());
        window.ShowFromTray();
        filter.SelectedIndex = 0;
    }

    private static async System.Threading.Tasks.Task AssertNoAdapterState(MainWindow window, DownloadMonitorService monitor, Action tick)
    {
        window.ShowFromTray();
        monitor.ConfigureAdapters(new Dictionary<string, bool> { ["wifi-id"] = false });
        tick();
        await monitor.RefreshAsync();
        Assert.Equal("NO ADAPTER", Named<TextBlock>(window, "LiveText").Text);
        Assert.Equal("No included adapter - right-click an adapter to Include it", Named<TextBlock>(window, "AdapterText").Text);
        Named<ComboBox>(window, "AdapterFilterBox").SelectedIndex = 1;
        window.ShowFromTray();
        Assert.Equal(Visibility.Visible, Named<TextBlock>(window, "EmptyText").Visibility);
        Assert.StartsWith("No included adapter", Named<TextBlock>(window, "EmptyText").Text);
    }

    [Fact]
    public void WindowResumeHideReopenAndExitSmoke()
    {
        Exception? failure = null;
        string step = "start";
        RunOnPrivateDesktop(() =>
        {
            Application? app = null;
            DownloadMonitorService? monitor = null;
            TestTray? tray = null;
            try
            {
                app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
                var provider = new Provider();
                double clock = 1;
                monitor = new DownloadMonitorService(new NetworkSpeedReader(provider, () => clock));
                MainWindow? window = null;
                tray = new TestTray();
                string path = Path.Combine(Path.GetTempPath(), "NetworkDownloadTrayTest-" + Guid.NewGuid() + ".json");
                window = new MainWindow(monitor, new AppSettings(), new SettingsService(path), tray,
                    new WindowsStartupService(new Store()));
                Isolate(window);
                monitor.SampleUpdated += (_, sample) => tray.Update(sample.Snapshot);
                tray.Update(new(0, "Test adapter", true, true));
                Assert.True(tray.IsCreated, tray.Error);
                window.Show();
                app.Dispatcher.BeginInvoke(new Action(async () =>
                {
                    try
                    {
                        step = "sampling and hide/show";
                        await monitor.RefreshAsync();
                        clock = 2; provider.Bytes += 10_000_000;
                        await monitor.RefreshAsync();
                        Assert.Equal("80 Mbps", ((TextBlock)window.FindName("SpeedText")).Text);
                        var grid = (DataGrid)window.FindName("AdapterGrid");
                        Assert.Equal(3, grid.Items.Count);
                        monitor.ResetMeasurements();
                        clock++;
                        await monitor.RefreshAsync();
                        Assert.True(monitor.Latest!.Snapshot.IsMeasuring);
                        clock++; provider.Bytes += 10_000_000;
                        await monitor.RefreshAsync();
                        window.Close();
                        Assert.False(window.IsVisible);
                        window.ShowFromTray();
                        Assert.True(window.IsVisible);
                        Assert.Equal("80 Mbps", ((TextBlock)window.FindName("SpeedText")).Text);
                        // Minimized keeps IsVisible true but must not update the UI; restoring catches up at once.
                        window.WindowState = WindowState.Minimized;
                        Assert.True(window.IsVisible);
                        clock++; provider.Bytes += 20_000_000;
                        await monitor.RefreshAsync();
                        Assert.Equal("80 Mbps", ((TextBlock)window.FindName("SpeedText")).Text);
                        window.WindowState = WindowState.Normal;
                        Assert.Equal("160 Mbps", ((TextBlock)window.FindName("SpeedText")).Text);
                        clock++; provider.Bytes += 10_000_000;
                        await monitor.RefreshAsync();
                        window.UpdateLayout();
                        string? output = Environment.GetEnvironmentVariable("NDT_TEST_ARTIFACTS");
                        if (output != null)
                        {
                            Directory.CreateDirectory(output);
                            var target = new RenderTargetBitmap((int)window.ActualWidth, (int)window.ActualHeight, 96, 96, System.Windows.Media.PixelFormats.Pbgra32);
                            target.Render(window);
                            var encoder = new PngBitmapEncoder();
                            encoder.Frames.Add(BitmapFrame.Create(target));
                            using var file = File.Create(Path.Combine(output, "window-smoke.png"));
                            encoder.Save(file);
                        }
                        step = "static window invariants";
                        AssertGridColumnInvariants(window);
                        AssertThemeBrushKeys();
                        step = "keyboard, layout and theme";
                        AssertWindowBehaviour(window);
                        step = "late window";
                        // Lazy startup path: a window first built after sampling began shows the latest sample on first open.
                        var late = new MainWindow(monitor, new AppSettings(), new SettingsService(path), tray,
                            new WindowsStartupService(new Store()));
                        Isolate(late);
                        late.ShowFromTray();
                        Assert.Equal("80 Mbps", ((TextBlock)late.FindName("SpeedText")).Text);
                        Assert.Equal(3, ((DataGrid)late.FindName("AdapterGrid")).Items.Count);
                        late.Close();
                        step = "focus across membership changes";
                        await AssertFocusSurvivesMembershipChanges(window, monitor, () => clock++);
                        step = "no adapter state";
                        await AssertNoAdapterState(window, monitor, () => clock++);
                        window.Hide();
                        step = "menu and checkboxes";
                        await AssertSettingsInteractions(monitor, () => clock++);
                        step = "window states";
                        await AssertWindowStates(monitor, provider, () => clock++);
                        step = "shutdown";
                        app.Shutdown();
                    }
                    catch (Exception ex) { failure = ex; app.Shutdown(); }
                }));
                app.Run();
            }
            catch (Exception ex) { failure = ex; }
            finally { monitor?.Dispose(); tray?.Dispose(); }
            // Generous: a normal run takes seconds, but a heavily loaded machine can be many times slower.
        }, TimeSpan.FromMinutes(3), () => $"Desktop smoke test did not exit (last step: {step}).");
        if (failure != null) System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(failure).Throw();
    }
}

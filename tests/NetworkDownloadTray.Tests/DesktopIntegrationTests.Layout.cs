using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net.NetworkInformation;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using NetworkDownloadTray.Models;
using NetworkDownloadTray.Services;

namespace NetworkDownloadTray.Tests;

public partial class DesktopIntegrationTests
{
    private static readonly string LongText = string.Concat(Enumerable.Repeat("Bộ chuyển đổi mạng tầng ba 网络适配器 ", 7));

    // More rows than fit on screen (a real machine has about 36), long non-ASCII text and huge counters.
    private sealed class CrowdedProvider : INetworkStatisticsProvider
    {
        public const int Count = 60;
        public long Step;
        public bool SingleLongName;
        public IReadOnlyList<AdapterStatistics> Read() => SingleLongName
            ? [Adapter(0, LongText)]
            : Enumerable.Range(0, Count).Select(i => Adapter(i, $"Ethernet {i:00} {LongText}")).ToList();
        private AdapterStatistics Adapter(int i, string name) => new($"crowd-{i:00}", name, $"Intel Ethernet {LongText} (test)",
            NetworkInterfaceType.Ethernet, OperationalStatus.Up, 900_000_000_000_000_000 + Step);
    }

    // DataGrid finishes column widths and scroll extents in posted work, which UpdateLayout alone does not run.
    private static void Settle(Window window)
    {
        window.UpdateLayout();
        window.Dispatcher.Invoke(() => { }, System.Windows.Threading.DispatcherPriority.ContextIdle);
        window.UpdateLayout();
    }

    // PNGs are for a person to look at; set NDT_TEST_ARTIFACTS to get one per scene.
    private static void Snapshot(Window window, string name)
    {
        if (Environment.GetEnvironmentVariable("NDT_TEST_ARTIFACTS") is not { } output) return;
        Directory.CreateDirectory(output);
        window.UpdateLayout();
        var content = (FrameworkElement)window.Content;
        var size = new Rect(0, 0, content.ActualWidth, content.ActualHeight);
        var visual = new DrawingVisual();
        using (var context = visual.RenderOpen())
        {
            context.DrawRectangle(window.Background, null, size);
            // An explicit view box: by default the brush crops to what was drawn and centres it, losing the margins.
            context.DrawRectangle(new VisualBrush(content) { ViewboxUnits = BrushMappingMode.Absolute, Viewbox = size }, null, size);
        }
        var target = new RenderTargetBitmap((int)size.Width, (int)size.Height, 96, 96, PixelFormats.Pbgra32);
        target.Render(visual);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(target));
        using var file = File.Create(Path.Combine(output, name + ".png"));
        encoder.Save(file);
    }

    private static T Descendant<T>(DependencyObject root, Func<T, bool>? match = null) where T : DependencyObject =>
        Descendants(root, match).First();

    private static IEnumerable<T> Descendants<T>(DependencyObject root, Func<T, bool>? match = null) where T : DependencyObject
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is T found && (match is null || match(found))) yield return found;
            foreach (var nested in Descendants(child, match)) yield return nested;
        }
    }

    private static Rect BoundsIn(FrameworkElement element, Visual ancestor) =>
        element.TransformToAncestor(ancestor).TransformBounds(new Rect(element.RenderSize));

    private static bool Inside(Rect outer, Rect inner) => inner.Left >= outer.Left - 0.5 && inner.Top >= outer.Top - 0.5 &&
        inner.Right <= outer.Right + 0.5 && inner.Bottom <= outer.Bottom + 0.5;

    // Being in the tree is not being visible: the element must have a size, must not be cut by itself or a parent,
    // and must be reachable inside the viewport, which excludes the vertical scroll bar.
    private static void AssertFullyVisible(ScrollViewer scroll, FrameworkElement element, string scene)
    {
        string what = $"{scene}: {element.Name}";
        Assert.True(element.IsVisible && element.ActualWidth > 0 && element.ActualHeight > 0, what + " has no size");
        element.BringIntoView();
        scroll.UpdateLayout();
        var viewport = Descendant<ScrollContentPresenter>(scroll);
        var bounds = BoundsIn(element, viewport);
        Assert.True(Inside(new Rect(viewport.RenderSize), bounds), $"{what} {bounds} leaves the viewport {viewport.RenderSize}");
        for (DependencyObject? node = element; node is not null && node != viewport; node = VisualTreeHelper.GetParent(node))
        {
            if (node is not FrameworkElement parent || LayoutInformation.GetLayoutClip(parent) is not { } clip) continue;
            var own = BoundsIn(element, parent);
            Assert.True(Inside(clip.Bounds, own), $"{what} {own} is clipped by {parent.GetType().Name} {clip.Bounds}");
        }
    }

    private static bool IsTrimmed(TextBlock text)
    {
        var natural = new FormattedText(text.Text, CultureInfo.CurrentUICulture, text.FlowDirection,
            new Typeface(text.FontFamily, text.FontStyle, text.FontWeight, text.FontStretch), text.FontSize, Brushes.Black,
            VisualTreeHelper.GetDpi(text).PixelsPerDip);
        return natural.Width > text.ActualWidth + 1;
    }

    private static void AssertLayout(MainWindow window, bool diagnostics, string scene)
    {
        window.UpdateLayout();
        var scroll = Named<ScrollViewer>(window, "RootScroll");
        List<string> names = ["LiveBadge", "SpeedText", "AdapterText", "AutoStartCheckBox", "StartMinimizedCheckBox",
            "DiagnosticsCheckBox", "StartupPathText", "TrayStatusText", "TrayButton", "ExitButton"];
        if (diagnostics) names.AddRange(["AdapterCountText", "AdapterFilterBox", "RefreshButton", "CopyButton", "AdapterGrid"]);
        var elements = names.Select(x => Named<FrameworkElement>(window, x)).ToList();
        foreach (var element in elements) AssertFullyVisible(scroll, element, scene);

        var content = Named<Grid>(window, "RootGrid");
        for (int i = 0; i < elements.Count; i++)
            for (int j = i + 1; j < elements.Count; j++)
            {
                var overlap = Rect.Intersect(BoundsIn(elements[i], content), BoundsIn(elements[j], content));
                Assert.True(overlap.IsEmpty || overlap.Width < 0.5 || overlap.Height < 0.5,
                    $"{scene}: {elements[i].Name} overlaps {elements[j].Name} by {overlap}");
            }

        // Text that may be cut short has to offer the whole of it in a tooltip.
        foreach (var name in new[] { "StartupPathText", "TrayStatusText" })
        {
            var text = Named<TextBlock>(window, name);
            Assert.Equal(text.Text, text.ToolTip);
        }
        if (diagnostics)
        {
            var count = Named<TextBlock>(window, "AdapterCountText");
            Assert.False(IsTrimmed(count), $"{scene}: '{count.Text}' is cut at {count.ActualWidth}");
            Assert.True(Named<DataGrid>(window, "AdapterGrid").ActualHeight >= 100,
                $"{scene}: grid height {Named<DataGrid>(window, "AdapterGrid").ActualHeight}");
        }
        scroll.ScrollToTop();
        scroll.UpdateLayout();
    }

    // However long the list, a scroll thumb stays whole and large enough to grab.
    private static void AssertScrollThumbs(Window window, string scene)
    {
        foreach (var bar in Descendants<ScrollBar>(window, x => x.IsVisible))
        {
            var track = Descendant<Track>(bar);
            bool vertical = bar.Orientation == Orientation.Vertical;
            if (track.Thumb is not { IsVisible: true } thumb) continue;
            double length = vertical ? thumb.ActualHeight : thumb.ActualWidth;
            Assert.True(length >= 23.5 && LayoutInformation.GetLayoutClip(thumb) is null,
                $"{scene}: {bar.Orientation} thumb {length} is short or clipped on a track {track.RenderSize}");
        }
    }

    // Every column of the first and last row can be scrolled clear of both grid scroll bars.
    private static void AssertGridReachable(DataGrid grid, string scene)
    {
        foreach (var row in new[] { grid.Items[0], grid.Items[grid.Items.Count - 1] })
            foreach (var column in grid.Columns)
            {
                grid.ScrollIntoView(row, column);
                grid.UpdateLayout();
                var cell = (DataGridCell)column.GetCellContent(row).Parent;
                var scroller = Descendant<ScrollViewer>(grid);
                // ScrollIntoView may leave a column half shown: scroll it to the left edge as a user would.
                scroller.ScrollToHorizontalOffset(scroller.HorizontalOffset +
                    BoundsIn(cell, Descendant<ScrollContentPresenter>(scroller)).Left);
                grid.UpdateLayout();
                var viewport = Descendant<ScrollContentPresenter>(scroller);
                var bounds = BoundsIn(cell, viewport);
                // A column wider than the viewport can only be required to start inside it.
                bool across = bounds.Width > viewport.ActualWidth
                    ? bounds.Left < viewport.ActualWidth && bounds.Right > 0
                    : bounds.Left >= -0.5 && bounds.Right <= viewport.ActualWidth + 0.5;
                Assert.True(across && bounds.Top >= -0.5 && bounds.Bottom <= viewport.ActualHeight + 0.5,
                    $"{scene}: {column.Header} {bounds} cannot be shown in {viewport.RenderSize} offset {scroller.HorizontalOffset} extent {scroller.ExtentWidth} view {scroller.ViewportWidth} widths {string.Join(",", grid.Columns.Select(c => c.ActualWidth))}");
                var text = (TextBlock)cell.Content ?? throw new InvalidOperationException("Cell without text.");
                if (text.Text.Length > 0) Assert.Equal(text.Text, text.ToolTip);
            }
    }

    // The focused row must be scrolled back into the grid's viewport, not merely realized.
    private static void AssertRowShown(DataGrid grid)
    {
        var cell = Assert.IsType<DataGridCell>(Keyboard.FocusedElement);
        var viewport = Descendant<ScrollContentPresenter>(Descendant<ScrollViewer>(grid));
        var bounds = BoundsIn(cell, viewport);
        Assert.True(bounds.Top >= -0.5 && bounds.Bottom <= viewport.ActualHeight + 0.5,
            $"Focused row {bounds} is outside {viewport.RenderSize}");
    }

    // Widths below, at and between the design sizes; heights on both sides of the compact layout. Windows limits
    // a window to the real screen (1024x768 on CI), so nothing larger is asked for.
    private static void AssertEveryScene(MainWindow window)
    {
        var grid = Named<DataGrid>(window, "AdapterGrid");
        var diagnostics = Named<CheckBox>(window, "DiagnosticsCheckBox");
        Size[] sizes = [new(640, 420), new(700, 480), new(800, 650), new(814, 600), new(900, 700), new(960, 728), new(1000, 745)];
        foreach (bool highContrast in new[] { false, true })
        {
            window.ApplyTheme(highContrast);
            foreach (var size in sizes)
            {
                window.FitToWorkArea(new Rect(0, 0, size.Width, size.Height));
                window.Width = size.Width; window.Height = size.Height;
                window.UpdateLayout();
                Assert.Equal(size, new Size(window.Width, window.Height));
                foreach (bool shown in new[] { true, false })
                {
                    diagnostics.IsChecked = shown;
                    Assert.Equal(shown ? Visibility.Visible : Visibility.Collapsed,
                        Named<Grid>(window, "DiagnosticsPanel").Visibility);
                    // The height rules follow the viewport, which a hidden panel does not change.
                    window.Height = size.Height - 1; window.UpdateLayout();
                    window.Height = size.Height; window.UpdateLayout();
                    string scene = $"{(highContrast ? "contrast" : "dark")}-{size.Width}x{size.Height}-{(shown ? "grid" : "plain")}";
                    Settle(window);
                    Snapshot(window, scene);
                    AssertLayout(window, shown, scene);
                    if (shown) AssertGridReachable(grid, scene);
                    if (!highContrast) AssertScrollThumbs(window, scene); // High Contrast keeps the system scroll bars
                }
                diagnostics.IsChecked = true;
            }
        }
        window.ApplyTheme(false);
    }

    private static async Task AssertLayoutUnderStress()
    {
        var provider = new CrowdedProvider();
        double clock = 1;
        using var monitor = new DownloadMonitorService(new NetworkSpeedReader(provider, () => clock));
        async Task Sample() { clock++; provider.Step += 50_000_000_000; await monitor.RefreshAllAsync(); }
        await Sample();
        await Sample();

        string otherCopy = $"\"C:\\{string.Concat(Enumerable.Repeat("Thư mục rất dài\\", 20))}NetworkDownloadTray.exe\"";
        // A broken tray shows its error in the footer, next to the two buttons.
        var tray = new TestTray { IsCreated = false, Error = "Tray error (test): " + LongText };
        var window = new MainWindow(monitor, new AppSettings(), new SettingsService(TempSettingsPath()), tray,
            new WindowsStartupService(new Store { Command = otherCopy }, () => ThisExe, _ => true));
        Isolate(window);
        var now = DateTime.UtcNow;
        window.UtcNow = () => now;
        window.ShowFromTray();
        var grid = Named<DataGrid>(window, "AdapterGrid");
        Assert.Equal(CrowdedProvider.Count, grid.Items.Count);
        Assert.Equal("24000000 Mbps", Named<TextBlock>(window, "SpeedText").Text);

        try
        {
            AssertEveryScene(window);
            Assert.Equal(tray.Error, Named<TextBlock>(window, "TrayStatusText").Text);
        }
        // Esc below only hides while a tray icon exists; after a failure, shutdown must be able to close the window,
        // or its "Tray is unavailable" dialog would replace the real assertion message.
        finally { tray.IsCreated = true; }

        // Focus on a row far outside the realized ones survives a refresh and a membership change while hidden.
        grid.ScrollIntoView(grid.Items[50], grid.Columns[1]);
        Settle(window);
        FocusCell(grid, 50, 1);
        string name = FocusedAdapter();
        grid.ScrollIntoView(grid.Items[0]);
        Settle(window);
        // Only the focused container is kept off screen; the rows around it are really virtualized away.
        Assert.Null(grid.ItemContainerGenerator.ContainerFromIndex(40));
        window.RefreshView();
        Settle(window);
        Assert.Equal(name, FocusedAdapter());
        AssertRowShown(grid);
        grid.ScrollIntoView(grid.Items[0]);
        Settle(window);
        Press(window, Key.Escape);
        monitor.ConfigureAdapters(new Dictionary<string, bool> { ["crowd-03"] = false });
        now += TimeSpan.FromSeconds(60);
        await Sample();
        await Sample();
        window.ShowFromTray();
        Settle(window);
        Assert.True(grid.IsKeyboardFocusWithin);
        Assert.Equal(name, FocusedAdapter());
        AssertRowShown(grid);

        // One included adapter with a very long name wraps in the speed card without pushing anything out.
        monitor.ConfigureAdapters(new Dictionary<string, bool>());
        provider.SingleLongName = true;
        now += TimeSpan.FromSeconds(60);
        await Sample();
        await Sample();
        window.ShowFromTray();
        Assert.Contains(LongText.Trim(), Named<TextBlock>(window, "AdapterText").Text);
        foreach (var size in new Size[] { new(640, 420), new(800, 650), new(1000, 745) })
        {
            window.FitToWorkArea(new Rect(0, 0, size.Width, size.Height));
            window.Width = size.Width; window.Height = size.Height;
            window.UpdateLayout();
            string scene = $"long-name-{size.Width}x{size.Height}";
            Settle(window);
            Snapshot(window, scene);
            AssertLayout(window, true, scene);
        }
        window.Hide();
    }
}

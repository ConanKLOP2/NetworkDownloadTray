using System;
using System.Collections.Generic;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using H.NotifyIcon;
using NetworkDownloadTray.Services;

namespace NetworkDownloadTray.Tests;

public class TrayTests
{
    // Values are injected; Windows settings are never changed.
    [Fact]
    public void OnlyADwordOfOneSelectsTheLightTaskbar()
    {
        Assert.True(TaskbarTheme.IsLight(1));
        foreach (var other in new object?[] { null, 0, 2, -1, 1L, "1", new byte[] { 1 } })
            Assert.False(TaskbarTheme.IsLight(other));
    }

    [Fact]
    public void IconCacheFollowsTextSizeAndThemeAndRetriesAFailedPush()
    {
        var cache = new TrayIconCache();
        var pushed = new List<(string, int, bool)>();
        void Push(string text, int size, bool light) => pushed.Add((text, size, light));
        cache.Apply("46", 16, false, Push);
        cache.Apply("46", 16, false, Push);
        cache.Apply("46", 16, true, Push);
        cache.Apply("46", 20, true, Push);
        cache.Apply("47", 20, true, Push);
        Assert.Equal([("46", 16, false), ("46", 16, true), ("46", 20, true), ("47", 20, true)], pushed);

        Assert.Throws<InvalidOperationException>(() => cache.Apply("48", 20, true, (_, _, _) => throw new InvalidOperationException()));
        Assert.True(cache.IsDirty);
        // Even going back to the value shown before the failure has to be pushed again.
        cache.Apply("47", 20, true, Push);
        Assert.Equal(5, pushed.Count);
        Assert.False(cache.IsDirty);
    }

    [Fact]
    public void HighContrastDrawsTheDigitsInTheSystemTextColour()
    {
        Assert.Null(TaskbarTheme.ContrastColor(0x7E, unchecked((int)0xFFFFFFFF)));
        Assert.Equal(0xFF00FF00u, TaskbarTheme.ContrastColor(0x7F, 0x0000FF00));
        // Same shape and size as the themed icon; only the lit pixels change colour, whichever the taskbar theme.
        byte[] themed = TrayIconRenderer.EncodeIco("46"), contrast = TrayIconRenderer.EncodeIco("46", 16, true, 0xFF00FF00);
        Assert.Equal(themed.Length, contrast.Length);
        for (int p = 62; p < 62 + 16 * 16 * 4; p += 4)
            Assert.Equal(BitConverter.ToUInt32(themed, p) == 0 ? 0 : 0xFF00FF00u, BitConverter.ToUInt32(contrast, p));
        Assert.Equal(themed[(62 + 16 * 16 * 4)..], contrast[(62 + 16 * 16 * 4)..]);

        var cache = new TrayIconCache();
        int pushes = 0;
        void Push(string text, int size, bool light) => pushes++;
        cache.Apply("46", 16, false, Push);
        cache.Apply("46", 16, false, Push, 0xFF00FF00);
        cache.Apply("46", 16, false, Push, 0xFF00FF00);
        cache.Apply("46", 16, false, Push);
        Assert.Equal(3, pushes);
    }

    [Fact]
    public void TaskbarThemeComesFromTheSystemValueNotTheAppValue()
    {
        var values = new Dictionary<string, object> { ["SystemUsesLightTheme"] = 1, ["AppsUseLightTheme"] = 0 };
        Assert.True(TaskbarTheme.IsLightTaskbar(name => values.GetValueOrDefault(name)));
        values = new() { ["SystemUsesLightTheme"] = 0, ["AppsUseLightTheme"] = 1 };
        Assert.False(TaskbarTheme.IsLightTaskbar(name => values.GetValueOrDefault(name)));
    }

    [Theory]
    [InlineData(46.4, false, true, "46")]
    [InlineData(0, false, true, "0")]
    [InlineData(15000, false, true, "9999")]
    [InlineData(46, true, true, "...")]
    [InlineData(46, false, false, "-")]
    [InlineData(46, true, false, "-")]
    public void IconTextFollowsTheSampleState(double speed, bool measuring, bool available, string expected) =>
        Assert.Equal(expected, TrayIconRenderer.DisplayText(speed, measuring, available));

    [Theory]
    [InlineData(15000.4, false, true, "Download: 15000 Mbps\nWi-Fi")]
    [InlineData(0, false, true, "Download: 0 Mbps\nWi-Fi")]
    [InlineData(46, true, true, "Download: measuring...\nWi-Fi")]
    [InlineData(46, true, false, "Download: unavailable\nWi-Fi")]
    public void TooltipShowsTheFullValueAndState(double speed, bool measuring, bool available, string expected) =>
        Assert.Equal(expected, TrayIconService.Tooltip(new(speed, "Wi-Fi", measuring, available)));

    [Fact]
    public void LongTooltipIsCutAt120Characters()
    {
        string tooltip = TrayIconService.Tooltip(new(1, new string('a', 300), false, true));
        Assert.Equal(120, tooltip.Length);
        Assert.StartsWith("Download: 1 Mbps\naaa", tooltip);
    }

    // Constructing the service registers nothing with the shell (that happens on the first Update).
    [Fact]
    public void DoubleClickRunsTheBoldDefaultMenuItemsAction() => OnStaThread(() =>
    {
        int opened = 0;
        using var tray = new TrayIconService(() => opened++, () => { }, () => false);
        var items = tray.NativeIcon.ContextMenu.Items;
        Assert.Equal(FontWeights.Bold, ((MenuItem)items[0]).FontWeight);
        Assert.NotEqual(FontWeights.Bold, ((MenuItem)items[2]).FontWeight);
        tray.NativeIcon.RaiseEvent(new RoutedEventArgs(TaskbarIcon.TrayLeftMouseDoubleClickEvent));
        Assert.Equal(1, opened);
        Assert.False(tray.IsCreated);
    });

    [Fact]
    public void MenuOffersOpenAndExitAndEachRunsItsOwnAction() => OnStaThread(() =>
    {
        int opened = 0, exited = 0;
        using var tray = new TrayIconService(() => opened++, () => exited++, () => false);
        var items = tray.NativeIcon.ContextMenu.Items;
        Assert.Equal(3, items.Count);
        var open = (MenuItem)items[0];
        var exit = (MenuItem)items[2];
        Assert.Equal("Open", open.Header);
        Assert.IsType<Separator>(items[1]);
        Assert.Equal("Exit", exit.Header);
        open.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        Assert.Equal((1, 0), (opened, exited));
        exit.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        Assert.Equal((1, 1), (opened, exited));
    });

    private static void OnStaThread(Action body)
    {
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            try { body(); }
            catch (Exception ex) { failure = ex; }
        }) { IsBackground = true };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        Assert.True(thread.Join(TimeSpan.FromSeconds(30)));
        if (failure != null) System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(failure).Throw();
    }
}

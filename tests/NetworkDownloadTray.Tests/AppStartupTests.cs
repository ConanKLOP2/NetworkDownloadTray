using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.NetworkInformation;
using System.Threading.Tasks;
using NetworkDownloadTray.Models;
using NetworkDownloadTray.Services;

namespace NetworkDownloadTray.Tests;

public class AppStartupTests
{
    private const string ThisExe = @"C:\Apps\NetworkDownloadTray.exe";

    private sealed class Store : IStartupStore
    {
        public string? Command;
        public bool Fail;
        public string? Read() => Fail ? throw new UnauthorizedAccessException("denied (test)") : Command;
        public void Write(string? command) => throw new InvalidOperationException("Startup must only read.");
    }

    private sealed class Provider : INetworkStatisticsProvider
    {
        public IReadOnlyList<AdapterStatistics> Read() =>
        [
            new("wifi-id", "Wi-Fi", "Intel Wireless (test)", NetworkInterfaceType.Wireless80211, OperationalStatus.Up, 1),
            new("virtual-id", "vEthernet", "Hyper-V Virtual Ethernet", NetworkInterfaceType.Ethernet, OperationalStatus.Up, 1)
        ];
    }

    private static (AppSettings Settings, DownloadMonitorService Monitor) Start(AppSettings saved, Store store)
    {
        string path = Path.Combine(Path.GetTempPath(), "NetworkDownloadTrayTest-" + Guid.NewGuid() + ".json");
        try
        {
            new SettingsService(path).Save(saved);
            var monitor = new DownloadMonitorService(new NetworkSpeedReader(new Provider(), () => 1));
            var settings = App.LoadStartupSettings(new SettingsService(path),
                new WindowsStartupService(store, () => ThisExe, _ => true), monitor);
            return (settings, monitor);
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public async Task SavedOverridesReachTheMonitor()
    {
        var saved = new AppSettings { AdapterOverrides = new() { ["wifi-id"] = false, ["virtual-id"] = true } };
        var (settings, monitor) = Start(saved, new Store());
        using (monitor)
        {
            await monitor.RefreshAsync();
            Assert.Equal(new[] { ("wifi-id", "Exclude", false), ("virtual-id", "Include", true) },
                monitor.Latest!.Diagnostics.Select(x => (x.Id, x.SelectionMode, x.Included)));
            Assert.Equal(saved.AdapterOverrides, settings.AdapterOverrides);
        }
    }

    [Theory]
    [InlineData(false, "\"" + ThisExe + "\"", true)]
    [InlineData(true, null, false)]
    [InlineData(true, "\"C:\\Other\\NetworkDownloadTray.exe\"", false)]
    public void AutoStartComesFromTheRunEntryNotTheFile(bool saved, string? command, bool expected)
    {
        var (settings, monitor) = Start(new AppSettings { AutoStartWithWindows = saved }, new Store { Command = command });
        using (monitor) Assert.Equal(expected, settings.AutoStartWithWindows);
    }

    [Fact]
    public async Task UnreadableRunEntryKeepsTheSavedValueAndStillAppliesOverrides()
    {
        var saved = new AppSettings { AutoStartWithWindows = true, AdapterOverrides = new() { ["wifi-id"] = false } };
        var (settings, monitor) = Start(saved, new Store { Fail = true });
        using (monitor)
        {
            Assert.True(settings.AutoStartWithWindows);
            await monitor.RefreshAsync();
            Assert.False(monitor.Latest!.Diagnostics.Single(x => x.Id == "wifi-id").Included);
        }
    }

    [Theory]
    [InlineData(false, true, true)]
    [InlineData(false, false, true)]
    [InlineData(true, true, false)]
    [InlineData(true, false, true)] // no tray icon: a hidden window could never be reached
    public void WindowIsShownUnlessItCanStartInTheTray(bool startMinimized, bool trayCreated, bool shown) =>
        Assert.Equal(shown, App.ShouldShowWindow(new AppSettings { StartMinimizedToTray = startMinimized }, trayCreated));
}

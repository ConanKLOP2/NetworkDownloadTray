using System;
using NetworkDownloadTray.Services;

namespace NetworkDownloadTray.Tests;

public class StartupTests
{
    private sealed class Store : IStartupStore
    {
        public string? Command;
        public string? Read() => Command;
        public void Write(string? command) => Command = command;
    }
    [Fact]
    public void QuotesPublishedPathAndRemovesOnlyOwnEntry()
    {
        var store = new Store();
        var service = new WindowsStartupService(store, () => @"C:\My Apps\NetworkDownloadTray.exe", _ => true);
        service.SetEnabled(true);
        Assert.Equal("\"C:\\My Apps\\NetworkDownloadTray.exe\"", store.Command);
        Assert.True(service.IsEnabled());
        service.SetEnabled(false);
        Assert.Null(store.Command);
    }

    [Theory]
    [InlineData(@"""C:\Apps\NetworkDownloadTray.exe""", true)]
    [InlineData(@"""c:\apps\networkdownloadtray.EXE"" --minimized", true)]
    [InlineData(@"C:\Apps\NetworkDownloadTray.exe", true)]
    [InlineData(@"""C:\Other\ndt-rust-tray.exe""", false)]
    [InlineData("   ", false)]
    [InlineData(null, false)]
    public void OnlyAnEntryForThisExeCountsAsEnabled(string? command, bool expected)
    {
        var service = new WindowsStartupService(new Store { Command = command }, () => @"C:\Apps\NetworkDownloadTray.exe", _ => true);
        Assert.Equal(expected, service.IsEnabled());
    }

    [Theory]
    [InlineData(@"C:\Program Files\dotnet\dotnet.exe", true)]
    [InlineData(@"C:\missing.exe", false)]
    [InlineData("relative.exe", true)]
    public void RejectsInvalidStartupTarget(string path, bool exists)
    {
        var store = new Store();
        var service = new WindowsStartupService(store, () => path, _ => exists);
        Assert.Throws<InvalidOperationException>(() => service.SetEnabled(true));
        Assert.Null(store.Command);
    }
}

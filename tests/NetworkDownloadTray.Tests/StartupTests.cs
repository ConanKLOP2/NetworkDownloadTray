using System;
using Microsoft.Win32;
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
    [InlineData(@"""C:\Other\NetworkDownloadTray.exe""")]
    [InlineData(@"C:\Other\ndt-rust-tray.exe --minimized")]
    public void DisablingLeavesAnotherCopysEntry(string command)
    {
        var store = new Store { Command = command };
        var service = new WindowsStartupService(store, () => @"C:\Apps\NetworkDownloadTray.exe", _ => true);
        service.SetEnabled(false);
        Assert.Equal(command, store.Command);
    }

    [Theory]
    [InlineData(@"""C:\Apps\NetworkDownloadTray.exe""", true)]
    [InlineData(@"""c:\apps\networkdownloadtray.EXE"" --minimized", true)]
    [InlineData(@"C:\Apps\NetworkDownloadTray.exe", true)]
    [InlineData(@"""C:\Other\ndt-rust-tray.exe""", false)]
    [InlineData("   ", false)]
    [InlineData(null, false)]
    [InlineData(@"C:\Apps\NetworkDownloadTray.exe --minimized", true)]
    [InlineData(@"  C:\Apps\NetworkDownloadTray.EXE /x  ", true)]
    [InlineData(@"""C:\Apps\NetworkDownloadTray.exe", true)]
    [InlineData(@"""C:\Apps\NetworkDownloadTray.exe.old""", false)]
    [InlineData(@"C:\Apps\Launcher.exe C:\Apps\NetworkDownloadTray.exe", false)]
    [InlineData(@"""", false)]
    public void OnlyAnEntryForThisExeCountsAsEnabled(string? command, bool expected)
    {
        var service = new WindowsStartupService(new Store { Command = command }, () => @"C:\Apps\NetworkDownloadTray.exe", _ => true);
        Assert.Equal(expected, service.IsEnabled());
    }

    [Theory]
    [InlineData(@"C:\Program Files\dotnet\dotnet.exe", true)]
    [InlineData(@"C:\missing.exe", false)]
    [InlineData("relative.exe", true)]
    [InlineData(@"C:\Apps\NetworkDownloadTray.dll", true)]
    [InlineData(@"C:\Program Files\dotnet\DOTNET.EXE", true)]
    [InlineData(null, true)]
    public void RejectsInvalidStartupTarget(string? path, bool exists)
    {
        var store = new Store();
        var service = new WindowsStartupService(store, () => path, _ => exists);
        Assert.Throws<InvalidOperationException>(() => service.SetEnabled(true));
        Assert.Null(store.Command);
    }

    [Fact]
    public void DefaultRegistryStoreUsesTheCurrentUserRunKey() =>
        Assert.Equal(@"Software\Microsoft\Windows\CurrentVersion\Run", new RegistryStartupStore().KeyPath);

    // Works only on a uniquely named temporary subkey, never on the real Run key.
    [Fact]
    public void RegistryStoreWritesReadsAndDeletesItsOwnValue()
    {
        const string parent = @"Software\NetworkDownloadTray.Tests";
        string path = parent + @"\" + Guid.NewGuid().ToString("N");
        try
        {
            var store = new RegistryStartupStore(path);
            Assert.Null(store.Read());
            store.Write("\"C:\\Apps\\NetworkDownloadTray.exe\"");
            Assert.Equal("\"C:\\Apps\\NetworkDownloadTray.exe\"", store.Read());
            using (var key = Registry.CurrentUser.OpenSubKey(path, writable: true)!)
            {
                Assert.Equal(["NetworkDownloadTray"], key.GetValueNames());
                key.SetValue("Neighbour", "kept");
            }
            store.Write(null);
            Assert.Null(store.Read());
            store.Write(null); // deleting a missing value is not an error
            using (var key = Registry.CurrentUser.OpenSubKey(path)!)
                Assert.Equal(["Neighbour"], key.GetValueNames());
        }
        finally
        {
            Registry.CurrentUser.DeleteSubKeyTree(path, throwOnMissingSubKey: false);
            bool empty;
            using (var key = Registry.CurrentUser.OpenSubKey(parent))
                empty = key is { SubKeyCount: 0, ValueCount: 0 };
            if (empty) Registry.CurrentUser.DeleteSubKey(parent, throwOnMissingSubKey: false);
        }
    }
}

using System;
using System.IO;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using NetworkDownloadTray.Services;

namespace NetworkDownloadTray.Tests;

internal static class TestLogRedirect
{
    internal static readonly string Folder = Path.Combine(Path.GetTempPath(), "NetworkDownloadTrayTests", "log-" + Guid.NewGuid().ToString("N"));

    // Runs before any test, so no test writes fake errors into the user's real app.log.
    [ModuleInitializer]
    internal static void Apply() => AppLog.Folder = Folder;
}

public class AppLogTests
{
    [Fact]
    public void RateLimitIsPerOperationAndLogIsRedirected()
    {
        Assert.Equal(TestLogRedirect.Folder, AppLog.Folder);
        string first = "Test A " + Guid.NewGuid(), second = "Test B " + Guid.NewGuid();
        AppLog.Error(first, new IOException("one"));
        AppLog.Error(second, new IOException("two"));
        AppLog.Error(first, new IOException("repeated"));
        string log = File.ReadAllText(Path.Combine(AppLog.Folder, "app.log"));
        Assert.Contains(first + ": System.IO.IOException: one", log);
        Assert.Contains(second + ": System.IO.IOException: two", log);
        Assert.DoesNotContain("repeated", log);
    }

    [Fact]
    public void NativeImportsSearchOnlySystem32()
    {
        var attribute = Assert.Single(typeof(AppLog).Assembly.GetCustomAttributes(typeof(DefaultDllImportSearchPathsAttribute), false));
        Assert.Equal(DllImportSearchPath.System32, ((DefaultDllImportSearchPathsAttribute)attribute).Paths);
    }
}

using System.Runtime.InteropServices;
using System.Windows.Threading;

namespace NetworkDownloadTray.Services;

internal interface IMemoryTrim
{
    void RequestTrim();
    void CancelTrim();
}

internal static class MemoryTrimmer
{
    [DllImport("kernel32.dll")]
    private static extern IntPtr GetCurrentProcess();
    [DllImport("kernel32.dll")]
    private static extern bool SetProcessWorkingSetSize(IntPtr process, IntPtr minimum, IntPtr maximum);

    // Compacting GC, then hand idle pages back to Windows. Pages fault back on demand; private bytes do not change.
    public static void Trim()
    {
        GC.Collect(2, GCCollectionMode.Forced, blocking: true, compacting: true);
        SetProcessWorkingSetSize(GetCurrentProcess(), -1, -1);
    }
}

// Debounced trim for the "lives in the tray" state: once the window stays hidden (or after a minimized start) the
// working set drops from ~100 MB to a few MB. Must be created and used on the UI thread.
internal sealed class MemoryTrimScheduler
{
    private readonly DispatcherTimer _timer;
    private readonly Action _trim;

    public MemoryTrimScheduler(TimeSpan delay, Action? trim = null)
    {
        _trim = trim ?? MemoryTrimmer.Trim;
        _timer = new DispatcherTimer { Interval = delay };
        _timer.Tick += (_, _) =>
        {
            _timer.Stop();
            TrimCount++;
            try { _trim(); }
            catch (Exception ex) { AppLog.Error("Trim memory", ex); }
        };
    }

    internal int TrimCount { get; private set; }
    internal bool IsPending => _timer.IsEnabled;

    public void Request() { _timer.Stop(); _timer.Start(); }
    public void Cancel() => _timer.Stop();
}

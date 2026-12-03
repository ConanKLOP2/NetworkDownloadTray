using System.Runtime.InteropServices;

namespace NetworkDownloadTray.Services;

// One instance per Windows session. A second launch signals a named event so the first one shows its window.
internal sealed class SingleInstance : IDisposable
{
    private const int AnyProcess = -1;

    [DllImport("user32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern bool AllowSetForegroundWindow(int processId);

    private readonly EventWaitHandle _show;
    private readonly bool _createdShow;
    private readonly Mutex _mutex;
    private RegisteredWaitHandle? _wait;

    public SingleInstance(string name)
    {
        // The event is opened before the mutex is taken, so a signal sent while the first instance starts is kept.
        _show = new EventWaitHandle(false, EventResetMode.AutoReset, name + ".Show", out _createdShow);
        _mutex = new Mutex(true, name, out bool first);
        IsFirst = first;
    }

    public bool IsFirst { get; }

    // False when the running instance predates the event (nobody else had created it), so it cannot be asked.
    public bool SignalFirst()
    {
        if (IsFirst || _createdShow) return false;
        // This process was just launched by the user; pass its right to take the foreground to the first instance.
        AllowSetForegroundWindow(AnyProcess);
        return _show.Set();
    }

    // The callback runs on a thread-pool thread.
    public void Listen(Action show)
    {
        if (IsFirst) _wait ??= ThreadPool.RegisterWaitForSingleObject(_show, (_, _) => show(), null, Timeout.Infinite, false);
    }

    // Must run on the thread that created the instance (mutex ownership).
    public void Dispose()
    {
        _wait?.Unregister(null);
        if (IsFirst) _mutex.ReleaseMutex();
        _mutex.Dispose();
        _show.Dispose();
    }
}

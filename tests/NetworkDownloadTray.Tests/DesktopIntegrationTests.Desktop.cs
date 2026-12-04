using System;
using System.Runtime.InteropServices;
using System.Threading;

namespace NetworkDownloadTray.Tests;

public partial class DesktopIntegrationTests
{
    private delegate uint ThreadStartRoutine(IntPtr parameter);

    [DllImport("user32.dll", EntryPoint = "CreateDesktopW", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr CreateDesktop(string name, IntPtr device, IntPtr mode, int flags, uint access, IntPtr security);
    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool SetThreadDesktop(IntPtr desktop);
    [DllImport("user32.dll")]
    private static extern bool CloseDesktop(IntPtr desktop);
    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr CreateThread(IntPtr security, nint stackSize, ThreadStartRoutine start, IntPtr parameter,
        uint flags, out uint id);
    [DllImport("kernel32.dll")]
    private static extern uint WaitForSingleObject(IntPtr handle, uint milliseconds);
    [DllImport("kernel32.dll")]
    private static extern bool CloseHandle(IntPtr handle);
    [DllImport("ole32.dll")]
    private static extern int CoInitializeEx(IntPtr reserved, uint model);
    [DllImport("ole32.dll")]
    private static extern void CoUninitialize();

    // Runs the body on an STA thread attached to its own, never displayed Windows desktop. Windows there cannot become
    // the foreground window and receive no input, so whoever is using the machine can neither take the keyboard focus
    // away from the test nor feed it keys, modifiers or clicks. The thread is native because a managed STA thread
    // already owns a COM window by the time its code runs, and such a thread can no longer change desktops.
    private static void RunOnPrivateDesktop(Action body, TimeSpan timeout, Func<string> timeoutMessage)
    {
        const uint GenericAll = 0x10000000, ApartmentThreaded = 2, Signaled = 0;
        IntPtr desktop = CreateDesktop("NetworkDownloadTrayTest-" + Guid.NewGuid().ToString("N"),
            IntPtr.Zero, IntPtr.Zero, 0, GenericAll, IntPtr.Zero);
        Assert.True(desktop != IntPtr.Zero, $"CreateDesktop failed: {Marshal.GetLastWin32Error()}");
        Exception? failure = null;
        ThreadStartRoutine start = _ =>
        {
            // Nothing may escape a native thread: an unhandled exception would take the test host down.
            try
            {
                if (!SetThreadDesktop(desktop))
                    throw new InvalidOperationException($"SetThreadDesktop failed: {Marshal.GetLastWin32Error()}");
                Marshal.ThrowExceptionForHR(CoInitializeEx(IntPtr.Zero, ApartmentThreaded));
                try
                {
                    Assert.Equal(ApartmentState.STA, Thread.CurrentThread.GetApartmentState());
                    body();
                }
                finally { CoUninitialize(); }
            }
            catch (Exception ex) { failure = ex; }
            return 0;
        };
        IntPtr thread = CreateThread(IntPtr.Zero, 0, start, IntPtr.Zero, 0, out _);
        Assert.True(thread != IntPtr.Zero, $"CreateThread failed: {Marshal.GetLastWin32Error()}");
        bool exited = WaitForSingleObject(thread, (uint)timeout.TotalMilliseconds) == Signaled;
        // A hung thread still runs inside the delegate: keep it alive for the rest of the process.
        if (!exited) GCHandle.Alloc(start);
        GC.KeepAlive(start);
        CloseHandle(thread);
        Assert.True(exited, timeoutMessage());
        CloseDesktop(desktop);
        if (failure != null) System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(failure).Throw();
    }
}

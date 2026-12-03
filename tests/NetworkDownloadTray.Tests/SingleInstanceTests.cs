using System;
using System.Threading;
using NetworkDownloadTray.Services;

namespace NetworkDownloadTray.Tests;

// Random names only: the real app's mutex and event are never touched.
public class SingleInstanceTests
{
    private static string Name() => @"Local\NetworkDownloadTrayTest-" + Guid.NewGuid();

    [Fact]
    public void SecondLaunchAsksTheFirstToShow()
    {
        string name = Name();
        using var shown = new SemaphoreSlim(0);
        using var first = new SingleInstance(name);
        Assert.True(first.IsFirst);
        using (var second = new SingleInstance(name))
        {
            Assert.False(second.IsFirst);
            // Sent before the first instance listens (it is still starting): the signal must be kept.
            Assert.True(second.SignalFirst());
        }
        first.Listen(() => shown.Release());
        Assert.True(shown.Wait(TimeSpan.FromSeconds(10)));
        using (var third = new SingleInstance(name)) Assert.True(third.SignalFirst());
        Assert.True(shown.Wait(TimeSpan.FromSeconds(10)));
        Assert.False(first.SignalFirst());
    }

    [Fact]
    public void RunningInstanceWithoutTheEventCannotBeAsked()
    {
        string name = Name();
        using var older = new Mutex(true, name);
        using var second = new SingleInstance(name);
        Assert.False(second.IsFirst);
        Assert.False(second.SignalFirst());
        older.ReleaseMutex();
    }

    [Fact]
    public void DisposeFreesTheName()
    {
        string name = Name();
        new SingleInstance(name).Dispose();
        using var next = new SingleInstance(name);
        Assert.True(next.IsFirst);
    }
}

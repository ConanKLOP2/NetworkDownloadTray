using System;
using System.Threading.Tasks;
using NetworkDownloadTray.Services;
using static NetworkDownloadTray.Tests.TestDispatcher;

namespace NetworkDownloadTray.Tests;

public class MemoryTrimTests
{
    [Fact]
    public void TrimDoesNotThrow() => MemoryTrimmer.Trim();

    [Fact]
    public void RequestsAreDebouncedAndCancelable() => RunOnDispatcher(async () =>
    {
        int calls = 0;
        // Wide margins: on a loaded machine a delay can overshoot by a few hundred milliseconds.
        var scheduler = new MemoryTrimScheduler(TimeSpan.FromMilliseconds(1000), () => calls++);
        scheduler.Request();
        await Task.Delay(600);
        scheduler.Request(); // restarts the delay: nothing may run before ~1600 ms after the first request
        await Task.Delay(600);
        Assert.Equal(0, calls);
        Assert.True(scheduler.IsPending);
        await WaitFor(() => calls == 1);
        await Task.Delay(1300);
        Assert.Equal(1, calls); // one trim for two requests, and it does not repeat
        Assert.False(scheduler.IsPending);

        scheduler.Request();
        scheduler.Cancel();
        await Task.Delay(1300);
        Assert.Equal(1, calls);
    });

    [Fact]
    public void FailingTrimIsSwallowedAndSchedulerKeepsWorking() => RunOnDispatcher(async () =>
    {
        int calls = 0;
        var scheduler = new MemoryTrimScheduler(TimeSpan.FromMilliseconds(50),
            () => { calls++; throw new InvalidOperationException("boom"); });
        scheduler.Request();
        await WaitFor(() => calls == 1);
        scheduler.Request();
        await WaitFor(() => calls == 2);
    });
}

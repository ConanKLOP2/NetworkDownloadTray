using System;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Threading;
using NetworkDownloadTray.Services;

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
        Assert.Equal(1, scheduler.TrimCount);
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

    private static async Task WaitFor(Func<bool> condition)
    {
        for (int i = 0; i < 100 && !condition(); i++) await Task.Delay(50);
        Assert.True(condition());
    }

    private static void RunOnDispatcher(Func<Task> body)
    {
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            var dispatcher = Dispatcher.CurrentDispatcher;
            dispatcher.BeginInvoke(new Action(async () =>
            {
                try { await body(); }
                catch (Exception ex) { failure = ex; }
                finally { dispatcher.BeginInvokeShutdown(DispatcherPriority.Background); }
            }));
            Dispatcher.Run();
        }) { IsBackground = true };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        Assert.True(thread.Join(TimeSpan.FromSeconds(20)), "dispatcher test timed out");
        if (failure is not null) throw failure;
    }
}

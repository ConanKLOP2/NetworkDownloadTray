using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Net.NetworkInformation;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Threading;
using Microsoft.Win32;
using NetworkDownloadTray.Services;

namespace NetworkDownloadTray.Tests;

public class MonitorTests
{
    private sealed class BlockingProvider : INetworkStatisticsProvider
    {
        public readonly ManualResetEventSlim Entered = new(), Release = new(true);
        public long Bytes = 100;
        public int Calls, MaxActive;
        private int _active;
        public IReadOnlyList<AdapterStatistics> Read()
        {
            long bytes = Interlocked.Read(ref Bytes);
            int active = Interlocked.Increment(ref _active);
            if (active > MaxActive) MaxActive = active;
            Interlocked.Increment(ref Calls);
            Entered.Set();
            Release.Wait(TimeSpan.FromSeconds(10));
            Interlocked.Decrement(ref _active);
            return [new("wifi", "Wi-Fi", "Intel wireless", NetworkInterfaceType.Wireless80211, OperationalStatus.Up, bytes)];
        }
    }

    [Fact]
    public async Task ConfigureAdaptersDoesNotWaitForInFlightReadAndDiscardsIt()
    {
        var provider = new BlockingProvider();
        double clock = 1;
        var reader = new NetworkSpeedReader(provider, () => clock);
        Assert.True(reader.ReadWithDiagnostics().Snapshot.IsMeasuring);
        clock = 2;
        provider.Bytes = 1_000_100;
        provider.Release.Reset();
        provider.Entered.Reset();
        var inFlight = Task.Run(reader.ReadWithDiagnostics);
        Assert.True(provider.Entered.Wait(TimeSpan.FromSeconds(5)));
        var watch = Stopwatch.StartNew();
        reader.ConfigureAdapters(new Dictionary<string, bool> { ["wifi"] = true });
        watch.Stop();
        Assert.True(watch.ElapsedMilliseconds < 100, $"ConfigureAdapters took {watch.ElapsedMilliseconds} ms");
        Assert.False(inFlight.IsCompleted);
        provider.Release.Set();
        var result = (await inFlight).Snapshot;
        Assert.Equal(0d, result.MegabitsPerSecond);
        Assert.True(result.IsMeasuring);
        // The pre-reconfigure counters must not become the baseline, or this read would report 8 Mbps.
        clock = 3; provider.Bytes = 2_000_100;
        Assert.True(reader.ReadWithDiagnostics().Snapshot.IsMeasuring);
        clock = 4; provider.Bytes = 3_000_100;
        var next = reader.ReadWithDiagnostics();
        Assert.Equal(8d, next.Snapshot.MegabitsPerSecond);
        Assert.Equal("Include", next.Diagnostics[0].SelectionMode);
    }

    [Fact]
    public async Task ResetDuringInFlightReadDoesNotBlockOrSpike()
    {
        var provider = new BlockingProvider();
        double clock = 1;
        var reader = new NetworkSpeedReader(provider, () => clock);
        reader.ReadWithDiagnostics();
        clock = 2; provider.Bytes = 1_000_100;
        provider.Release.Reset(); provider.Entered.Reset();
        var inFlight = Task.Run(reader.ReadWithDiagnostics);
        Assert.True(provider.Entered.Wait(TimeSpan.FromSeconds(5)));
        var watch = Stopwatch.StartNew();
        reader.Reset();
        Assert.True(watch.ElapsedMilliseconds < 100);
        provider.Release.Set();
        Assert.True((await inFlight).Snapshot.IsMeasuring);
        clock = 3; provider.Bytes = 2_000_100;
        Assert.True(reader.ReadWithDiagnostics().Snapshot.IsMeasuring);
    }

    [Fact]
    public async Task OverlappingReadsAreSerialized()
    {
        var provider = new BlockingProvider();
        double clock = 1;
        var reader = new NetworkSpeedReader(provider, () => clock);
        provider.Release.Reset();
        var first = Task.Run(reader.ReadWithDiagnostics);
        var second = Task.Run(reader.ReadWithDiagnostics);
        Assert.True(provider.Entered.Wait(TimeSpan.FromSeconds(5)));
        await Task.Delay(50);
        provider.Release.Set();
        await Task.WhenAll(first, second);
        Assert.Equal(2, provider.Calls);
        Assert.Equal(1, provider.MaxActive);
    }

    [Fact]
    public void TrackerSampleAllocatesNothingAfterWarmUp()
    {
        var tracker = new AdapterCounterTracker();
        var counters = new Dictionary<string, long>();
        for (int i = 0; i < 36; i++) counters["adapter-" + i] = i;
        double time = 0;
        for (int i = 0; i < 100; i++) { time++; tracker.Sample(counters, time); }
        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 1000; i++) { time++; tracker.Sample(counters, time); }
        Assert.Equal(0, GC.GetAllocatedBytesForCurrentThread() - before);
    }

    [Fact]
    public void LockPausesSamplingAndUnlockResumes() => RunOnDispatcher(async () =>
    {
        var provider = new BlockingProvider();
        double clock = 1;
        int samples = 0;
        using var monitor = new DownloadMonitorService(new NetworkSpeedReader(provider, () => clock));
        monitor.SampleUpdated += (_, _) => samples++;
        monitor.OnSessionUnlocked();
        Assert.False(monitor.IsSampling);
        Assert.Equal(0, Volatile.Read(ref provider.Calls));
        monitor.Start();
        Assert.True(monitor.IsSampling);
        await WaitFor(() => samples == 1);

        monitor.OnSessionLocked();
        Assert.False(monitor.IsSampling);
        int calls = Volatile.Read(ref provider.Calls);
        await Task.Delay(1300);
        Assert.Equal(calls, Volatile.Read(ref provider.Calls));
        monitor.OnSuspended();
        monitor.OnResumed();
        Assert.False(monitor.IsSampling);

        clock = 5;
        monitor.OnSessionUnlocked();
        Assert.True(monitor.IsSampling);
        await WaitFor(() => samples == 2);
        Assert.True(monitor.Latest!.Snapshot.IsMeasuring);

        // Suspend must not stop the timer: an unreported automatic resume would leave it stopped.
        monitor.OnSuspended();
        Assert.True(monitor.IsSampling);
        monitor.OnResumed();
        Assert.True(monitor.IsSampling);

        monitor.Dispose();
        monitor.OnSessionUnlocked();
        monitor.OnResumed();
        Assert.False(monitor.IsSampling);
    });

    [Fact]
    public void ConnectDoesNotResumeWhileStillLocked() => RunOnDispatcher(async () =>
    {
        var provider = new BlockingProvider();
        using var monitor = new DownloadMonitorService(new NetworkSpeedReader(provider, () => 1));
        monitor.Start();
        monitor.OnSessionLocked();
        monitor.OnSessionDisconnected();
        monitor.OnSessionConnected();
        Assert.False(monitor.IsSampling);
        monitor.OnSessionUnlocked();
        Assert.True(monitor.IsSampling);
        monitor.OnSessionDisconnected();
        monitor.OnSessionUnlocked();
        Assert.False(monitor.IsSampling);
        monitor.OnSessionConnected();
        Assert.True(monitor.IsSampling);
        await Task.CompletedTask;
    });

    [Fact]
    public void TimerKeepsSamplingEverySecond() => RunOnDispatcher(async () =>
    {
        int samples = 0;
        using var monitor = new DownloadMonitorService(new NetworkSpeedReader(new BlockingProvider(), () => 1));
        Assert.Equal(TimeSpan.FromSeconds(1), monitor.SamplingInterval);
        monitor.SampleUpdated += (_, _) => samples++;
        monitor.Start();
        // Start samples once by itself; only the timer can deliver the later ones.
        await WaitFor(() => samples >= 3);
    });

    // Each handler is exercised on its own: a later one must not be able to hide a missing reset.
    [Theory]
    [InlineData("suspend")] [InlineData("resume")] [InlineData("lock")] [InlineData("unlock")]
    [InlineData("disconnect")] [InlineData("connect")]
    public void EveryPowerAndSessionHandlerDiscardsTheBaseline(string handler) => RunOnDispatcher(async () =>
    {
        var provider = new BlockingProvider();
        double clock = 1;
        // Never started, so no handler can take a sample of its own.
        using var monitor = new DownloadMonitorService(new NetworkSpeedReader(provider, () => clock));
        await monitor.RefreshAsync();
        clock = 2; provider.Bytes = 1_000_100;
        await monitor.RefreshAsync();
        Assert.Equal(8d, monitor.Latest!.Snapshot.MegabitsPerSecond);
        Action action = handler switch
        {
            "suspend" => monitor.OnSuspended,
            "resume" => monitor.OnResumed,
            "lock" => monitor.OnSessionLocked,
            "unlock" => monitor.OnSessionUnlocked,
            "disconnect" => monitor.OnSessionDisconnected,
            _ => monitor.OnSessionConnected
        };
        action();
        clock = 3; provider.Bytes = 2_000_100;
        await monitor.RefreshAsync();
        Assert.True(monitor.Latest.Snapshot.IsMeasuring);
        Assert.Equal(0d, monitor.Latest.Snapshot.MegabitsPerSecond);
    });

    [Fact]
    public void WindowsPowerAndSessionEventsMapToTheirHandlers() => RunOnDispatcher(() =>
    {
        using var monitor = new DownloadMonitorService(new NetworkSpeedReader(new BlockingProvider(), () => 1));
        Assert.Equal<Delegate>((Action)monitor.OnSuspended, monitor.PowerAction(PowerModes.Suspend));
        Assert.Equal<Delegate>((Action)monitor.OnResumed, monitor.PowerAction(PowerModes.Resume));
        Assert.Equal<Delegate>((Action)monitor.ResetMeasurements, monitor.PowerAction(PowerModes.StatusChange));
        (SessionSwitchReason, Action?)[] expected =
        [
            (SessionSwitchReason.SessionLock, monitor.OnSessionLocked),
            (SessionSwitchReason.SessionUnlock, monitor.OnSessionUnlocked),
            (SessionSwitchReason.ConsoleDisconnect, monitor.OnSessionDisconnected),
            (SessionSwitchReason.RemoteDisconnect, monitor.OnSessionDisconnected),
            (SessionSwitchReason.ConsoleConnect, monitor.OnSessionConnected),
            (SessionSwitchReason.RemoteConnect, monitor.OnSessionConnected),
            (SessionSwitchReason.SessionLogon, null),
            (SessionSwitchReason.SessionLogoff, null),
            (SessionSwitchReason.SessionRemoteControl, null),
        ];
        foreach (var (reason, action) in expected)
            Assert.True(Equals(action, monitor.SessionAction(reason)), reason.ToString());
        return Task.CompletedTask;
    });

    [Fact]
    public void SystemEventsAreAppliedThroughTheDispatcher() => RunOnDispatcher(async () =>
    {
        using var monitor = new DownloadMonitorService(new NetworkSpeedReader(new BlockingProvider(), () => 1));
        monitor.Start();
        monitor.OnSessionSwitch(this, new SessionSwitchEventArgs(SessionSwitchReason.SessionLock));
        // Posted, never applied inline on the thread that raised the event.
        Assert.True(monitor.IsSampling);
        await WaitFor(() => !monitor.IsSampling);
        monitor.OnPowerModeChanged(this, new PowerModeChangedEventArgs(PowerModes.Resume));
        monitor.OnSessionSwitch(this, new SessionSwitchEventArgs(SessionSwitchReason.SessionUnlock));
        await WaitFor(() => monitor.IsSampling);
    });

    [Theory]
    [InlineData("reset")] [InlineData("configure")] [InlineData("dispose")]
    public void ResultOvertakenWhileReadingIsNotPublished(string change) => RunOnDispatcher(async () =>
    {
        var provider = new BlockingProvider();
        using var monitor = new DownloadMonitorService(new NetworkSpeedReader(provider, () => 1));
        int published = 0;
        monitor.SampleUpdated += (_, _) => published++;
        monitor.SpeedUpdated += (_, _) => published++;
        monitor.DiagnosticsUpdated += (_, _) => published++;
        provider.Release.Reset();
        var read = monitor.RefreshAsync();
        Assert.True(provider.Entered.Wait(TimeSpan.FromSeconds(10)));
        if (change == "reset") monitor.ResetMeasurements();
        else if (change == "configure") monitor.ConfigureAdapters(new Dictionary<string, bool> { ["wifi"] = false });
        else monitor.Dispose();
        provider.Release.Set();
        await read;
        Assert.Equal(0, published);
        Assert.Null(monitor.Latest);
        await monitor.RefreshAsync();
        Assert.Equal(change == "dispose" ? 0 : 3, published);
    });

    [Fact]
    public void RefreshSkipsWhileBusyButRefreshAllWaitsAndReadsAgain() => RunOnDispatcher(async () =>
    {
        var provider = new BlockingProvider();
        using var monitor = new DownloadMonitorService(new NetworkSpeedReader(provider, () => 1));
        provider.Release.Reset();
        var first = monitor.RefreshAsync();
        Assert.True(provider.Entered.Wait(TimeSpan.FromSeconds(10)));
        // A tick during a slow read is dropped, not queued behind it.
        Assert.True(monitor.RefreshAsync().IsCompleted);
        var all = monitor.RefreshAllAsync();
        Assert.False(all.IsCompleted);
        provider.Release.Set();
        await first;
        await all;
        Assert.Equal(2, Volatile.Read(ref provider.Calls));
    });

    private sealed class FailOnceProvider : INetworkStatisticsProvider
    {
        private int _calls;
        public IReadOnlyList<AdapterStatistics> Read() => Interlocked.Increment(ref _calls) == 1
            ? throw new InvalidOperationException("injected provider failure") : [];
    }

    [Fact]
    public void UnexpectedProviderErrorDoesNotStopLaterSamples() => RunOnDispatcher(async () =>
    {
        using var monitor = new DownloadMonitorService(new NetworkSpeedReader(new FailOnceProvider(), () => 1));
        await monitor.RefreshAsync();
        Assert.Null(monitor.Latest);
        await monitor.RefreshAsync();
        Assert.NotNull(monitor.Latest);
    });

    [Fact]
    public void PowerEventsAreAppliedThroughTheDispatcher() => RunOnDispatcher(async () =>
    {
        var provider = new BlockingProvider();
        double clock = 1;
        using var monitor = new DownloadMonitorService(new NetworkSpeedReader(provider, () => clock));
        await monitor.RefreshAsync();
        monitor.OnPowerModeChanged(this, new PowerModeChangedEventArgs(PowerModes.Suspend));
        await Dispatcher.Yield(DispatcherPriority.ContextIdle);
        clock = 2; provider.Bytes = 1_000_100;
        await monitor.RefreshAsync();
        Assert.True(monitor.Latest!.Snapshot.IsMeasuring);
    });

    [Theory]
    [InlineData("lock")] [InlineData("disconnect")]
    public void StartWhileTheSessionIsAwayWaitsForItsReturn(string state) => RunOnDispatcher(async () =>
    {
        using var monitor = new DownloadMonitorService(new NetworkSpeedReader(new BlockingProvider(), () => 1));
        if (state == "lock") monitor.OnSessionLocked(); else monitor.OnSessionDisconnected();
        monitor.Start();
        Assert.False(monitor.IsSampling);
        if (state == "lock") monitor.OnSessionUnlocked(); else monitor.OnSessionConnected();
        Assert.True(monitor.IsSampling);
        await WaitFor(() => monitor.Latest != null);
    });

    [Fact]
    public void StartListensToWindowsOnceAndDisposeStopsListening() => RunOnDispatcher(() =>
    {
        using var monitor = new DownloadMonitorService(new NetworkSpeedReader(new BlockingProvider(), () => 1));
        (int, int) Listening() => (SystemEventHandlers("s_onPowerModeChangedEvent", monitor),
            SystemEventHandlers("s_onSessionSwitchEvent", monitor));
        Assert.Equal((0, 0), Listening());
        monitor.Start();
        monitor.Start();
        Assert.Equal((1, 1), Listening());
        monitor.Dispose();
        Assert.Equal((0, 0), Listening());
        Assert.Throws<ObjectDisposedException>(monitor.Start);
        Assert.Equal((0, 0), Listening());
        Assert.False(monitor.IsSampling);
        return Task.CompletedTask;
    });

    // SystemEvents cannot be asked who is subscribed, so this reads its private handler table. A runtime that renames
    // those fields fails here with a null reference rather than passing silently.
    private static int SystemEventHandlers(string eventKey, object target)
    {
        const BindingFlags Statics = BindingFlags.Static | BindingFlags.NonPublic;
        object key = typeof(SystemEvents).GetField(eventKey, Statics)!.GetValue(null)!;
        FieldInfo table = typeof(SystemEvents).GetField("s_handlers", Statics)!;
        if (table.GetValue(null) is not IDictionary handlers || handlers[key] is not IEnumerable entries) return 0;
        return entries.Cast<object>().Count(entry => ReferenceEquals(target, ((Delegate)entry.GetType()
            .GetField("_delegate", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(entry)!).Target));
    }

    private static async Task WaitFor(Func<bool> condition)
    {
        var watch = Stopwatch.StartNew();
        while (!condition())
        {
            Assert.True(watch.Elapsed < TimeSpan.FromSeconds(20), "Condition not reached.");
            await Task.Delay(10);
        }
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
        Assert.True(thread.Join(TimeSpan.FromSeconds(30)), "Dispatcher test did not exit.");
        if (failure != null) System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(failure).Throw();
    }
}

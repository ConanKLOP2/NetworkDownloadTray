using System.Windows.Threading;
using Microsoft.Win32;
using NetworkDownloadTray.Models;

namespace NetworkDownloadTray.Services;

// Samples off the UI thread; publishes immutable results on the WPF dispatcher.
// Sampling pauses while the session is locked/disconnected.
public sealed class DownloadMonitorService : IDisposable
{
    private readonly NetworkSpeedReader _reader;
    private readonly DispatcherTimer _timer;
    private readonly Dispatcher _dispatcher;
    private bool _disposed, _busy, _started, _locked, _disconnected;
    private int _generation;
    private Task _inFlight = Task.CompletedTask;

    public event EventHandler<DownloadSpeedSnapshot>? SpeedUpdated;
    public event EventHandler<IReadOnlyList<NetworkAdapterDiagnostic>>? DiagnosticsUpdated;
    public event EventHandler<NetworkReadResult>? SampleUpdated;
    public NetworkReadResult? Latest { get; private set; }

    public DownloadMonitorService(NetworkSpeedReader? reader = null)
    {
        _reader = reader ?? new();
        _dispatcher = Dispatcher.CurrentDispatcher;
        _timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        _timer.Tick += OnTick;
    }

    // True while the 1 s timer runs (never before Start, after Dispose, or while locked/disconnected).
    internal bool IsSampling => _timer.IsEnabled;
    internal TimeSpan SamplingInterval => _timer.Interval;

    public void ConfigureAdapters(IReadOnlyDictionary<string, bool> overrides)
    {
        _generation++;
        _reader.ConfigureAdapters(overrides);
    }

    public void Start()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (_started) return;
        _started = true;
        SystemEvents.PowerModeChanged += OnPowerModeChanged;
        SystemEvents.SessionSwitch += OnSessionSwitch;
        if (_locked || _disconnected) return;
        _timer.Start();
        _ = RefreshAsync();
    }

    internal void OnPowerModeChanged(object sender, PowerModeChangedEventArgs e) => Post(PowerAction(e.Mode));

    internal void OnSessionSwitch(object sender, SessionSwitchEventArgs e)
    {
        if (SessionAction(e.Reason) is { } action) Post(action);
    }

    internal Action PowerAction(PowerModes mode) => mode switch
    {
        PowerModes.Suspend => OnSuspended,
        PowerModes.Resume => OnResumed,
        _ => ResetMeasurements
    };

    // Null for session changes that do not affect sampling.
    internal Action? SessionAction(SessionSwitchReason reason) => reason switch
    {
        SessionSwitchReason.SessionLock => OnSessionLocked,
        SessionSwitchReason.SessionUnlock => OnSessionUnlocked,
        SessionSwitchReason.ConsoleDisconnect or SessionSwitchReason.RemoteDisconnect => OnSessionDisconnected,
        SessionSwitchReason.ConsoleConnect or SessionSwitchReason.RemoteConnect => OnSessionConnected,
        _ => null
    };

    // SystemEvents fire on their own thread; every state change happens on the dispatcher.
    private void Post(Action action)
    {
        if (!_disposed && !_dispatcher.HasShutdownStarted)
            _dispatcher.BeginInvoke(new Action(() => { if (!_disposed) action(); }));
    }

    internal void OnSessionLocked() { _locked = true; Pause(); }
    internal void OnSessionUnlocked() { _locked = false; Resume(); }
    internal void OnSessionDisconnected() { _disconnected = true; Pause(); }
    internal void OnSessionConnected() { _disconnected = false; Resume(); }
    // Suspend only resets: the timer cannot tick while asleep, and SystemEvents never reports
    // PBT_APMRESUMEAUTOMATIC, so stopping here could leave sampling stopped after wake.
    internal void OnSuspended() => ResetMeasurements();
    internal void OnResumed() => Resume();

    private void Pause()
    {
        _timer.Stop();
        ResetMeasurements();
    }

    private void Resume()
    {
        ResetMeasurements();
        if (_disposed || !_started || _locked || _disconnected) return;
        _timer.Start();
        _ = RefreshAsync();
    }

    private async void OnTick(object? sender, EventArgs e) => await RefreshAsync();

    internal void ResetMeasurements()
    {
        _generation++;
        _reader.Reset();
    }

    public Task RefreshAsync() => _disposed || _busy ? Task.CompletedTask : _inFlight = SampleAsync();

    // Refresh button: waits out a read in progress, then reads every adapter (not only the hot ones) at once.
    internal async Task RefreshAllAsync()
    {
        while (_busy) await _inFlight;
        _reader.RequestFullRead();
        await RefreshAsync();
    }

    private async Task SampleAsync()
    {
        _busy = true;
        int generation = _generation;
        try
        {
            NetworkReadResult result = await Task.Run(_reader.ReadWithDiagnostics);
            if (_disposed || generation != _generation) return;
            Latest = result;
            SampleUpdated?.Invoke(this, result);
            SpeedUpdated?.Invoke(this, result.Snapshot);
            DiagnosticsUpdated?.Invoke(this, result.Diagnostics);
        }
        catch (Exception ex)
        {
            AppLog.Error("Monitor update", ex);
        }
        finally { _busy = false; }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _generation++;
        _timer.Stop();
        _timer.Tick -= OnTick;
        if (!_started) return;
        SystemEvents.PowerModeChanged -= OnPowerModeChanged;
        SystemEvents.SessionSwitch -= OnSessionSwitch;
    }
}

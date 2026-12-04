using System.Diagnostics;
using System.Net.NetworkInformation;
using NetworkDownloadTray.Models;

namespace NetworkDownloadTray.Services;

// ConfigureAdapters/Reset are lock-free (the UI thread never waits on provider I/O): they publish an immutable
// override snapshot and bump a generation. Readers are serialized by _readGate, which only readers ever take.
public sealed class NetworkSpeedReader
{
    private readonly object _readGate = new();
    private readonly AdapterCounterTracker _tracker = new();
    private readonly Dictionary<string, long> _counters = new();
    private readonly INetworkStatisticsProvider _provider;
    private readonly Func<double> _clock;
    private readonly Dictionary<string, Decision> _cache = new();
    private int _stamp;
    private string[] _hotIds = [];
    private volatile IReadOnlyDictionary<string, bool> _overrides = new Dictionary<string, bool>();
    private int _resetGeneration, _appliedGeneration, _countTextFor = -1;
    private string _countText = string.Empty;

    // Touched only under _readGate. Diagnostic records are immutable, so sharing them across ticks is safe.
    private sealed class Decision
    {
        public int Stamp;
        public bool? Forced;
        public NetworkInterfaceType Type;
        public OperationalStatus Status;
        public string Name = "", Description = "", Reason = "";
        public NetworkAdapterDiagnostic? Diagnostic;
    }

    public NetworkSpeedReader(INetworkStatisticsProvider? provider = null, Func<double>? clock = null)
    {
        _provider = provider ?? new NetworkStatisticsProvider();
        _clock = clock ?? (() => Stopwatch.GetTimestamp() / (double)Stopwatch.Frequency);
    }

    public void ConfigureAdapters(IReadOnlyDictionary<string, bool> overrides)
    {
        _overrides = new Dictionary<string, bool>(overrides);
        Interlocked.Increment(ref _resetGeneration);
    }

    public void Reset() => Interlocked.Increment(ref _resetGeneration);

    internal const string NoIncludedAdapter = "No included adapter";

    // Explicit refresh: the next read covers every adapter; baselines are kept.
    internal void RequestFullRead() => (_provider as IHotAdapterProvider)?.RequestFullRead();

    public NetworkReadResult ReadWithDiagnostics()
    {
        lock (_readGate)
        {
            // Generation first: observing a generation implies observing the overrides published before it.
            int generation = Volatile.Read(ref _resetGeneration);
            var overrides = _overrides;
            if (!TryReadAdapters(generation, out var adapters)) return Unavailable;
            var diagnostics = Build(adapters, overrides, out string description);
            if (UpdateHotAdapters())
            {
                // A newly included adapter's bytes came from a partial read and may be stale, and the provider now owes
                // a full read. Take it right away so this tick is still the baseline (one Measuring tick, not two).
                _tracker.Reset();
                if (!TryReadAdapters(generation, out adapters)) return Unavailable;
                diagnostics = Build(adapters, overrides, out description);
            }
            double now = _clock();
            int current = Volatile.Read(ref _resetGeneration);
            if (current != _appliedGeneration) { _tracker.Reset(); _appliedGeneration = current; }
            bool available = _counters.Count > 0;
            // Reset/ConfigureAdapters ran during the provider read: the counters predate it (and may use stale
            // overrides), so they must not become a baseline. Discard them; the next read starts the new baseline.
            if (current != generation) return new(new(0, description, available, available), diagnostics);
            var (speed, measuring) = _tracker.Sample(_counters, now);
            return new(new(speed, description, measuring, available), diagnostics);
        }
    }

    private static readonly NetworkReadResult Unavailable = new(new(0, "Network statistics unavailable", false, false), []);

    // Returns false (after resetting the baseline and logging) when the OS refuses to list adapters.
    private bool TryReadAdapters(int generation, out IReadOnlyList<AdapterStatistics> adapters)
    {
        try { adapters = _provider.Read(); return true; }
        catch (NetworkInformationException ex)
        {
            _tracker.Reset();
            _appliedGeneration = generation;
            AppLog.Error("Read network adapters", ex);
            adapters = [];
            return false;
        }
    }

    // Tells a hot-adapter-aware provider which adapters feed the speed. Returns true when an adapter was ADDED to the
    // set on a read that was not a full one (its bytes may be stale). Touched only under _readGate.
    private bool UpdateHotAdapters()
    {
        if (_provider is not IHotAdapterProvider hot) return false;
        bool added = false;
        foreach (var id in _counters.Keys)
            if (Array.IndexOf(_hotIds, id) < 0) { added = true; break; }
        if (!added && _hotIds.Length == _counters.Count) return false;
        _hotIds = [.. _counters.Keys];
        hot.SetHotAdapters(_hotIds);
        return added && !hot.LastReadWasFull;
    }

    private List<NetworkAdapterDiagnostic> Build(IReadOnlyList<AdapterStatistics> adapters,
        IReadOnlyDictionary<string, bool> overrides, out string description)
    {
        var diagnostics = new List<NetworkAdapterDiagnostic>(adapters.Count);
        _counters.Clear();
        string? single = null;
        int stamp = ++_stamp, seen = 0;
        for (int i = 0; i < adapters.Count; i++)
        {
            var adapter = adapters[i];
            long? bytes = adapter.BytesReceived;
            bool? forced = overrides.TryGetValue(adapter.Id, out bool choice) ? choice : null;
            // Decision cache: the filter result depends only on these inputs, so identical inputs reuse it.
            if (!_cache.TryGetValue(adapter.Id, out var entry)) _cache[adapter.Id] = entry = new();
            if (entry.Stamp != stamp) { entry.Stamp = stamp; seen++; }
            if (entry.Diagnostic is null || entry.Forced != forced || entry.Type != adapter.Type
                || entry.Status != adapter.Status || entry.Name != adapter.Name || entry.Description != adapter.Description)
            {
                entry.Forced = forced; entry.Type = adapter.Type; entry.Status = adapter.Status;
                entry.Name = adapter.Name; entry.Description = adapter.Description;
                entry.Reason = AdapterFilter.GetExclusionReason(adapter.Name, adapter.Description,
                    adapter.Type, adapter.Status, forced);
                entry.Diagnostic = null;
            }
            string reason = entry.Reason;
            if (reason.Length == 0 && (!bytes.HasValue || bytes.Value < 0)) reason = "Statistics unavailable";
            bool included = reason.Length == 0;
            var diagnostic = entry.Diagnostic;
            if (diagnostic is null || diagnostic.BytesReceived != bytes || diagnostic.ExclusionReason != reason)
                entry.Diagnostic = diagnostic = new(adapter.Name, adapter.Description, adapter.Type,
                    adapter.Status, included, bytes, reason)
                {
                    Id = adapter.Id,
                    SelectionMode = forced switch { true => "Include", false => "Exclude", null => "Automatic" }
                };
            diagnostics.Add(diagnostic);
            if (included) { _counters[adapter.Id] = bytes!.Value; single ??= adapter.Description; }
        }
        if (_cache.Count != seen)
            foreach (var id in _cache.Where(x => x.Value.Stamp != stamp).Select(x => x.Key).ToList()) _cache.Remove(id);
        int count = _counters.Count;
        if (count != 1 && count != _countTextFor) { _countText = count == 0 ? NoIncludedAdapter : $"{count} included adapters"; _countTextFor = count; }
        description = count == 1 ? single! : _countText;
        return diagnostics;
    }
}

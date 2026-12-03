using System.ComponentModel;
using System.Diagnostics;
using System.Net.NetworkInformation;
using System.Runtime.InteropServices;
using NetworkDownloadTray.Services.Native;

namespace NetworkDownloadTray.Services;

public sealed record AdapterStatistics(string Id, string Name, string Description,
    NetworkInterfaceType Type, OperationalStatus Status, long? BytesReceived);

public interface INetworkStatisticsProvider
{
    IReadOnlyList<AdapterStatistics> Read();
}

public sealed class NetworkStatisticsProvider : INetworkStatisticsProvider, IHotAdapterProvider
{
    // Safety net for renames only; adapter add/remove is detected by the table signature on each full read
    // (at most FullReadIntervalMs late while the fast path runs; NetworkChange forces an immediate full read).
    internal const long MaxCacheAgeMs = 600_000;
    // Shorter refresh while a cached adapter has no native row (managed fallback path).
    internal const long NoRowCacheAgeMs = 30_000;
    // Static so providers are never rooted by NetworkChange; each instance compares generations.
    private static int _networkGeneration;

    static NetworkStatisticsProvider()
    {
        try
        {
            NetworkChange.NetworkAddressChanged += (_, _) => Interlocked.Increment(ref _networkGeneration);
            NetworkChange.NetworkAvailabilityChanged += (_, _) => Interlocked.Increment(ref _networkGeneration);
        }
        catch (Exception ex) when (ex is NetworkInformationException or PlatformNotSupportedException) { }
    }

    private sealed class CachedAdapter(NetworkInterface adapter, Guid? guid)
    {
        public readonly NetworkInterface Adapter = adapter;
        public readonly Guid? Guid = guid;
        public bool NoRow;
    }

    private readonly object _gate = new();
    private readonly Dictionary<Guid, int> _indexByGuid = [];
    private CachedAdapter[] _adapters = [];
    private OperationalStatus[] _status = [];
    private long[] _bytes = [];
    private bool[] _found = [];
    private volatile bool _invalid = true;
    private volatile bool _fullRequested;
    private int _seenGeneration;
    private long _enumeratedAt;
    private ulong _enumeratedSignature;
    private bool _hasNoRow;
    private bool _nativeFailureLogged;
    private readonly Func<long> _tick;
    // Fast path (GetIfEntry2 by Luid for the hot adapters); all guarded by _gate.
    internal const long FullReadIntervalMs = 5_000;
    internal const int HotLimit = 8;
    private string[] _hotIds = [];
    private int[] _hotIndex = [];
    private bool _hotDirty = true, _fastValid;
    private long _lastFullAt;
    private long[] _luid = [];
    private AdapterStatistics[] _records = [];
    private readonly byte[] _rowBuffer = GC.AllocateArray<byte>(IpHelperApi.RowSize, pinned: true);
    private readonly IntPtr _rowPtr;

    public NetworkStatisticsProvider() : this(null) { }

    internal NetworkStatisticsProvider(Func<long>? tick)
    {
        _tick = tick ?? (() => Environment.TickCount64);
        _rowPtr = Marshal.UnsafeAddrOfPinnedArrayElement(_rowBuffer, 0);
    }

    internal int EnumerationCount { get; private set; }
    internal int FullReadCount { get; private set; }
    // Test seams: the NetworkChange generation and the per-adapter native read (GetIfEntry2 by default).
    internal Func<int> Generation = static () => Volatile.Read(ref _networkGeneration);
    internal Func<IntPtr, int> EntryReader = static row => IpHelperApi.GetIfEntry2(row);
    // Test seam: XORed into the table signature to simulate an adapter being added/removed.
    internal ulong SignatureSalt;
    // Age after which the cache is refreshed; short while rows and managed adapters do not match one to one.
    internal long CurrentMaxAgeMs => _hasNoRow ? NoRowCacheAgeMs : MaxCacheAgeMs;

    internal void Invalidate() => _invalid = true;

    public bool LastReadWasFull { get; private set; } = true;

    public void RequestFullRead() => _fullRequested = true;

    public void SetHotAdapters(IReadOnlyCollection<string> ids)
    {
        lock (_gate)
        {
            _hotIds = [.. ids];
            _hotDirty = true;
        }
    }

    public IReadOnlyList<AdapterStatistics> Read()
    {
        lock (_gate)
        {
            if (CanReadFast() && TryReadFast() is { } fast)
            {
                LastReadWasFull = false;
                return fast;
            }
            LastReadWasFull = true;
            return ReadFull();
        }
    }

    private IReadOnlyList<AdapterStatistics> ReadFull()
    {
        _fastValid = false;
        _fullRequested = false;
        int error;
        IntPtr table;
        try { error = IpHelperApi.GetIfTable2(out table); }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException)
        {
            LogNativeFailure(ex);
            return ReadManaged();
        }
        if (error != 0)
        {
            LogNativeFailure(new Win32Exception(error));
            return ReadManaged();
        }
        try
        {
            bool fresh = false;
            ulong signature = IpHelperApi.TableSignature(table) ^ SignatureSalt;
            if (IsStale(signature)) { Enumerate(signature); fresh = true; }
            if (!Join(table, fresh) && !fresh)
            {
                // A cached adapter vanished: refresh membership now so this tick stays complete.
                Enumerate(signature);
                Join(table, true);
            }
            var result = BuildResult();
            FullReadCount++;
            _lastFullAt = _tick();
            _hotDirty = false;
            ResolveHot();
            return result;
        }
        finally { IpHelperApi.FreeMibTable(table); }
    }

    private void ResolveHot()
    {
        _hotIndex = new int[_hotIds.Length];
        _fastValid = _hotIds.Length is > 0 and <= HotLimit;
        for (int h = 0; h < _hotIds.Length; h++)
        {
            int index = -1;
            for (int i = 0; i < _adapters.Length; i++)
                if (_adapters[i].Adapter.Id == _hotIds[h]) { index = i; break; }
            _hotIndex[h] = index;
            if (index < 0 || !_found[index]) _fastValid = false;
        }
    }

    private bool CanReadFast() => _fastValid && !_hotDirty && !_invalid && !_fullRequested
        && Generation() == _seenGeneration
        && _tick() - _lastFullAt < FullReadIntervalMs;

    // Polls only the hot adapters by Luid. Returns null (caller does a full read) on any anomaly.
    private IReadOnlyList<AdapterStatistics>? TryReadFast()
    {
        var row = _rowPtr;
        try
        {
            foreach (int index in _hotIndex)
            {
                IpHelperApi.SetLookupLuid(row, _luid[index]);
                if (EntryReader(row) != 0) return null;
                // A reused Luid must not attribute another adapter's bytes to this Id.
                if (IpHelperApi.InterfaceGuid(row) != _adapters[index].Guid) return null;
                var status = (OperationalStatus)IpHelperApi.OperStatus(row);
                long bytes = IpHelperApi.InOctets(row);
                if (status != OperationalStatus.Up || bytes < _bytes[index]) return null;
                _status[index] = status;
                _bytes[index] = bytes;
                var adapter = _adapters[index].Adapter;
                _records[index] = new(adapter.Id, adapter.Name, adapter.Description, adapter.NetworkInterfaceType, status, bytes);
            }
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException) { return null; }
        return new List<AdapterStatistics>(_records);
    }

    private bool IsStale(ulong signature) => _invalid || Generation() != _seenGeneration
        || signature != _enumeratedSignature
        || _tick() - _enumeratedAt > CurrentMaxAgeMs;

    private void Enumerate(ulong signature)
    {
        int generation = Generation();
        var adapters = NetworkInterface.GetAllNetworkInterfaces();
        // Mark fresh only after a successful enumeration so a failure retries next tick.
        _invalid = false;
        _seenGeneration = generation;
        _enumeratedAt = _tick();
        _enumeratedSignature = signature;
        _hasNoRow = false;
        EnumerationCount++;
        _indexByGuid.Clear();
        _adapters = new CachedAdapter[adapters.Length];
        for (int i = 0; i < adapters.Length; i++)
        {
            Guid? guid = Guid.TryParse(adapters[i].Id, out var parsed) ? parsed : null;
            _adapters[i] = new(adapters[i], guid);
            if (guid is { } key) _indexByGuid.TryAdd(key, i);
        }
        _status = new OperationalStatus[adapters.Length];
        _bytes = new long[adapters.Length];
        _found = new bool[adapters.Length];
        _luid = new long[adapters.Length];
        _records = new AdapterStatistics[adapters.Length];
    }

    // Returns false when an adapter that previously had a table row is missing (removed adapter).
    private bool Join(IntPtr table, bool fresh)
    {
        Array.Clear(_found);
        int count = IpHelperApi.RowCount(table);
        Debug.Assert(count >= 0 && count <= (int.MaxValue - IpHelperApi.RowsOffset) / IpHelperApi.RowSize);
        for (int i = 0; i < count; i++)
        {
            IntPtr row = IpHelperApi.Row(table, i);
            if (!_indexByGuid.TryGetValue(IpHelperApi.InterfaceGuid(row), out int index))
            {
                // A table row the managed enumeration does not list yet (or never lists): keep the short refresh age.
                if (fresh) _hasNoRow = true;
                continue;
            }
            if (_found[index]) continue;
            _found[index] = true;
            _status[index] = (OperationalStatus)IpHelperApi.OperStatus(row);
            _bytes[index] = IpHelperApi.InOctets(row);
            _luid[index] = IpHelperApi.Luid(row);
        }
        bool complete = true;
        for (int i = 0; i < _adapters.Length; i++)
        {
            var cached = _adapters[i];
            if (_found[i] || cached.Guid is null) continue;
            // Adapters absent right after enumeration stay on the managed path until the next refresh.
            if (fresh) { cached.NoRow = true; _hasNoRow = true; }
            else if (!cached.NoRow) complete = false;
        }
        return complete;
    }

    private List<AdapterStatistics> BuildResult()
    {
        var result = new List<AdapterStatistics>(_adapters.Length);
        for (int i = 0; i < _adapters.Length; i++)
        {
            var adapter = _adapters[i].Adapter;
            result.Add(_records[i] = _found[i]
                ? new(adapter.Id, adapter.Name, adapter.Description, adapter.NetworkInterfaceType, _status[i], _bytes[i])
                : ToStatistics(adapter));
        }
        return result;
    }

    private void LogNativeFailure(Exception exception)
    {
        if (_nativeFailureLogged) return;
        _nativeFailureLogged = true;
        AppLog.Error("GetIfTable2", exception);
    }

    private static IReadOnlyList<AdapterStatistics> ReadManaged()
    {
        var result = new List<AdapterStatistics>();
        foreach (var adapter in NetworkInterface.GetAllNetworkInterfaces())
            result.Add(ToStatistics(adapter));
        return result;
    }

    private static AdapterStatistics ToStatistics(NetworkInterface adapter)
    {
        long? bytes = null;
        try { bytes = adapter.GetIPStatistics().BytesReceived; }
        catch (NetworkInformationException) { }
        return new(adapter.Id, adapter.Name, adapter.Description,
            adapter.NetworkInterfaceType, adapter.OperationalStatus, bytes);
    }
}

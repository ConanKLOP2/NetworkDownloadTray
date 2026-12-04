using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.NetworkInformation;
using System.Runtime.InteropServices;
using NetworkDownloadTray.Services;
using NetworkDownloadTray.Services.Native;

namespace NetworkDownloadTray.Tests;

public class FastPathTests
{
    // Reader-side fake. Partial=true makes reads "not full" unless SetHotAdapters asked for a full one (like the real provider).
    private sealed class HotProvider : INetworkStatisticsProvider, IHotAdapterProvider
    {
        public IReadOnlyList<AdapterStatistics> Values = [];
        public IReadOnlyList<AdapterStatistics>? FullValues; // what a full read returns when it differs from the partial one
        public bool Partial;
        public bool LastReadWasFull { get; private set; } = true;
        public List<string[]> HotSets = [];
        public int Reads;
        private bool _dirty;
        public IReadOnlyList<AdapterStatistics> Read()
        {
            Reads++;
            LastReadWasFull = !Partial || _dirty;
            _dirty = false;
            return LastReadWasFull && FullValues is not null ? FullValues : Values;
        }
        public void SetHotAdapters(IReadOnlyCollection<string> ids) { HotSets.Add([.. ids]); _dirty = true; }
        public void RequestFullRead() => _dirty = true;
    }

    private sealed class PlainProvider : INetworkStatisticsProvider
    {
        public IReadOnlyList<AdapterStatistics> Values = [];
        public IReadOnlyList<AdapterStatistics> Read() => Values;
    }

    private static AdapterStatistics Adapter(string id, long bytes) =>
        new(id, id, "Intel " + id, NetworkInterfaceType.Ethernet, OperationalStatus.Up, bytes);

    // Provider with a fixed clock and NetworkChange generation (real events must not race the assertions).
    private sealed class Host
    {
        public long Now;
        public readonly NetworkStatisticsProvider Provider;
        public string Id = "";
        private Host() => Provider = new NetworkStatisticsProvider(() => Now) { Generation = () => 0 };

        // Null on hosts without an Up adapter that has a native row and a Guid (then the real-path tests have nothing to poll).
        public static Host? Create(Action<NetworkStatisticsProvider>? configure = null)
        {
            var host = new Host();
            var provider = host.Provider;
            var rows = new HashSet<Guid>();
            if (IpHelperApi.GetIfTable2(out IntPtr table) != 0) return null;
            try
            {
                for (int i = 0; i < IpHelperApi.RowCount(table); i++) rows.Add(IpHelperApi.InterfaceGuid(IpHelperApi.Row(table, i)));
            }
            finally { IpHelperApi.FreeMibTable(table); }
            string? id = provider.Read().FirstOrDefault(x => x.Status == OperationalStatus.Up && x.BytesReceived.HasValue
                && Guid.TryParse(x.Id, out var g) && rows.Contains(g))?.Id;
            if (id is null) return null;
            host.Id = id;
            configure?.Invoke(provider);
            return host;
        }

        public IReadOnlyList<AdapterStatistics> Settle()
        {
            Provider.SetHotAdapters([Id]);
            var result = Provider.Read();
            Assert.True(Provider.LastReadWasFull);
            return result;
        }
    }

    [Fact]
    public void RequestedFullReadHappensOnceBeforeTheInterval()
    {
        if (Host.Create() is not { } host) return;
        host.Settle();
        host.Provider.RequestFullRead();
        int full = host.Provider.FullReadCount;
        host.Provider.Read();
        Assert.True(host.Provider.LastReadWasFull);
        Assert.Equal(full + 1, host.Provider.FullReadCount);
        host.Provider.Read();
        Assert.Equal(full + 1, host.Provider.FullReadCount);
    }

    [Fact]
    public async System.Threading.Tasks.Task RefreshAllReadsEveryAdapterWithoutResettingBaselines()
    {
        var provider = new HotProvider { Values = [Adapter("a", 0)], Partial = true };
        double clock = 1;
        using var monitor = new DownloadMonitorService(new NetworkSpeedReader(provider, () => clock));
        await monitor.RefreshAsync();
        clock = 2; provider.Values = [Adapter("a", 1_000_000)];
        await monitor.RefreshAsync();
        Assert.False(provider.LastReadWasFull);
        clock = 3; provider.Values = [Adapter("a", 3_000_000)];
        await monitor.RefreshAllAsync();
        Assert.True(provider.LastReadWasFull);
        Assert.False(monitor.Latest!.Snapshot.IsMeasuring);
        Assert.Equal(16, monitor.Latest.Snapshot.MegabitsPerSecond, 3);
    }

    [Fact]
    public void FastPathAvoidsFullReadsUntilIntervalPasses()
    {
        var host = Host.Create();
        if (host is null) return;
        var provider = host.Provider;
        var baseline = host.Settle();
        int enumerations = provider.EnumerationCount, fulls = provider.FullReadCount;
        var ids = baseline.Select(x => x.Id).ToArray();
        for (int i = 0; i < 20; i++)
        {
            host.Now += 100;
            var result = provider.Read();
            Assert.False(provider.LastReadWasFull);
            Assert.Equal(ids, result.Select(x => x.Id).ToArray());
        }
        Assert.Equal(enumerations, provider.EnumerationCount);
        Assert.Equal(fulls, provider.FullReadCount);
        var hot = provider.Read().Single(x => x.Id == host.Id);
        var managed = NetworkInterface.GetAllNetworkInterfaces().SingleOrDefault(x => x.Id == host.Id);
        if (managed is not null)
            Assert.InRange(Math.Abs(hot.BytesReceived!.Value - managed.GetIPStatistics().BytesReceived), 0, 10L * 1024 * 1024);
        host.Now += NetworkStatisticsProvider.FullReadIntervalMs + 1;
        provider.Read();
        Assert.True(provider.LastReadWasFull);
        Assert.Equal(fulls + 1, provider.FullReadCount);
    }

    [Fact]
    public void FullReadHappensExactlyAtTheInterval()
    {
        var host = Host.Create();
        if (host is null) return;
        var provider = host.Provider;
        host.Settle();
        host.Now += NetworkStatisticsProvider.FullReadIntervalMs - 1;
        provider.Read();
        Assert.False(provider.LastReadWasFull);
        host.Now += 1;
        provider.Read();
        Assert.True(provider.LastReadWasFull);
    }

    [Fact]
    public void HotSetChangeAndInvalidateForceFullRead()
    {
        var host = Host.Create();
        if (host is null) return;
        var provider = host.Provider;
        host.Settle();
        host.Now += 100;
        provider.Read();
        Assert.False(provider.LastReadWasFull);
        int fulls = provider.FullReadCount;
        provider.SetHotAdapters([host.Id]);
        provider.Read();
        Assert.True(provider.LastReadWasFull);
        Assert.Equal(fulls + 1, provider.FullReadCount);
        host.Now += 100;
        provider.Read();
        Assert.False(provider.LastReadWasFull);
        provider.Invalidate();
        provider.Read();
        Assert.True(provider.LastReadWasFull);
        Assert.Equal(fulls + 2, provider.FullReadCount);
    }

    [Fact]
    public void NetworkChangeGenerationForcesFullRead()
    {
        int generation = 0;
        var host = Host.Create(p => p.Generation = () => generation);
        if (host is null) return;
        host.Settle();
        host.Now += 100;
        host.Provider.Read();
        Assert.False(host.Provider.LastReadWasFull);
        generation++;
        host.Provider.Read();
        Assert.True(host.Provider.LastReadWasFull);
    }

    [Fact]
    public void MoreThanHotLimitAdaptersAlwaysReadFull()
    {
        var host = Host.Create();
        if (host is null) return;
        var provider = host.Provider;
        // The same resolvable Id repeated: HotLimit entries use the fast path, one more does not.
        provider.SetHotAdapters(Enumerable.Repeat(host.Id, NetworkStatisticsProvider.HotLimit).ToArray());
        provider.Read();
        host.Now += 100;
        provider.Read();
        Assert.False(provider.LastReadWasFull);
        provider.SetHotAdapters(Enumerable.Repeat(host.Id, NetworkStatisticsProvider.HotLimit + 1).ToArray());
        provider.Read();
        host.Now += 100;
        provider.Read();
        Assert.True(provider.LastReadWasFull);
    }

    [Fact]
    public void HotAdapterMissingFromCacheForcesFullRead()
    {
        var host = Host.Create();
        if (host is null) return;
        host.Provider.SetHotAdapters(["{00000000-0000-0000-0000-000000000000}"]);
        host.Provider.Read();
        host.Now += 100;
        host.Provider.Read();
        Assert.True(host.Provider.LastReadWasFull);
    }

    // Each anomaly the fast path must answer with a full read inside the SAME Read() call.
    public static IEnumerable<object[]> Anomalies() =>
    [
        ["error"], ["down"], ["bytes-backwards"], ["luid-reused"], ["missing-entry-point"],
    ];

    [Theory]
    [MemberData(nameof(Anomalies))]
    public void FastPathAnomalyFallsBackToFullReadImmediately(string anomaly)
    {
        var host = Host.Create();
        if (host is null) return;
        var provider = host.Provider;
        if (host.Settle().Single(x => x.Id == host.Id).BytesReceived is not > 0) return; // needs a counter that can go backwards
        host.Now += 100;
        provider.Read();
        Assert.False(provider.LastReadWasFull);
        int fulls = provider.FullReadCount;
        provider.EntryReader = row =>
        {
            if (anomaly == "missing-entry-point") throw new EntryPointNotFoundException();
            int error = IpHelperApi.GetIfEntry2(row);
            switch (anomaly)
            {
                case "error": return 1168;
                case "down": Marshal.WriteInt32(row, IpHelperApi.OperStatusOffset, 2); break;
                case "bytes-backwards": Marshal.WriteInt64(row, IpHelperApi.InOctetsOffset, 0); break;
                case "luid-reused": Marshal.WriteInt64(row, IpHelperApi.GuidOffset, 0x1234); break;
            }
            return error;
        };
        host.Now += 100;
        var result = provider.Read();
        Assert.True(provider.LastReadWasFull);
        Assert.Equal(fulls + 1, provider.FullReadCount);
        Assert.Contains(result, x => x.Id == host.Id);
    }

    [Fact]
    public void ReaderRereadsFullWhenAdapterIsAddedOnPartialRead()
    {
        var provider = new HotProvider { Partial = true };
        double clock = 1;
        var reader = new NetworkSpeedReader(provider, () => clock);
        provider.Values = [Adapter("a", 100)];
        reader.ReadWithDiagnostics();
        Assert.Equal([["a"]], provider.HotSets);
        clock++;
        provider.Values = [Adapter("a", 1000100)];
        Assert.Equal(8d, reader.ReadWithDiagnostics().Snapshot.MegabitsPerSecond);
        Assert.Single(provider.HotSets);
        int reads = provider.Reads;
        clock++;
        provider.Values = [Adapter("a", 2000100), Adapter("b", 50)];
        var snapshot = reader.ReadWithDiagnostics().Snapshot;
        // Stale partial data is dropped and the full re-read in the same tick becomes the baseline: one Measuring tick.
        Assert.Equal(reads + 2, provider.Reads);
        Assert.Equal(0d, snapshot.MegabitsPerSecond);
        Assert.True(snapshot.IsMeasuring);
        Assert.Equal(["a", "b"], provider.HotSets[1].Order().ToArray());
        clock++;
        provider.Values = [Adapter("a", 3000100), Adapter("b", 1000050)];
        Assert.InRange(reader.ReadWithDiagnostics().Snapshot.MegabitsPerSecond, 15.9d, 16.1d);
    }

    [Fact]
    public void ReaderKeepsTickWhenAdapterIsAddedOnFullRead()
    {
        var provider = new HotProvider();
        double clock = 1;
        var reader = new NetworkSpeedReader(provider, () => clock);
        provider.Values = [Adapter("a", 100)];
        reader.ReadWithDiagnostics();
        int reads = provider.Reads;
        clock++;
        provider.Values = [Adapter("a", 1000100), Adapter("b", 50)];
        var snapshot = reader.ReadWithDiagnostics().Snapshot;
        Assert.Equal(reads + 1, provider.Reads);
        Assert.Equal(8d, snapshot.MegabitsPerSecond);
        Assert.False(snapshot.IsMeasuring);
        Assert.Equal(2, provider.HotSets.Count);
    }

    [Fact]
    public void ReaderKeepsTickWhenIncludedSetOnlyShrinks()
    {
        var provider = new HotProvider { Partial = true };
        double clock = 1;
        var reader = new NetworkSpeedReader(provider, () => clock);
        provider.Values = [Adapter("a", 100), Adapter("b", 100)];
        reader.ReadWithDiagnostics();
        clock++;
        provider.Values = [Adapter("a", 1000100), Adapter("b", 1000100)];
        reader.ReadWithDiagnostics();
        int reads = provider.Reads;
        clock++;
        reader.ConfigureAdapters(new Dictionary<string, bool> { ["b"] = false });
        provider.Values = [Adapter("a", 2000100), Adapter("b", 2000100)];
        reader.ReadWithDiagnostics(); // override change: baseline tick
        Assert.Equal(reads + 1, provider.Reads);
        // The provider is told to stop polling the dropped adapter.
        Assert.Equal(2, provider.HotSets.Count);
        Assert.Equal(["a"], provider.HotSets[^1]);
        clock++;
        provider.Values = [Adapter("a", 3000100), Adapter("b", 3000100)];
        Assert.Equal(8d, reader.ReadWithDiagnostics().Snapshot.MegabitsPerSecond);
    }

    [Fact]
    public void ReaderWithPlainProviderBehavesAsBefore()
    {
        var provider = new PlainProvider();
        double clock = 1;
        var reader = new NetworkSpeedReader(provider, () => clock);
        provider.Values = [Adapter("a", 100)];
        reader.ReadWithDiagnostics();
        clock++;
        provider.Values = [Adapter("a", 1000100), Adapter("b", 50)];
        var snapshot = reader.ReadWithDiagnostics().Snapshot;
        Assert.Equal(8d, snapshot.MegabitsPerSecond);
        Assert.False(snapshot.IsMeasuring);
    }

    [Fact]
    public void StaleBytesOfNewlyIncludedAdapterNeverProduceSpike()
    {
        var provider = new HotProvider { Partial = true };
        double clock = 1;
        var reader = new NetworkSpeedReader(provider, () => clock);
        provider.Values = [Adapter("a", 100)];
        reader.ReadWithDiagnostics();
        clock++;
        // "b" shows up on a partial read with a stale (old) counter; the full re-read has the real, much larger one.
        provider.Values = [Adapter("a", 1000100), Adapter("b", 100)];
        provider.FullValues = [Adapter("a", 1000100), Adapter("b", 5_000_000_000)];
        Assert.Equal(0d, reader.ReadWithDiagnostics().Snapshot.MegabitsPerSecond);
        clock++;
        provider.Values = [Adapter("a", 2000100), Adapter("b", 5_000_000_100)];
        Assert.InRange(reader.ReadWithDiagnostics().Snapshot.MegabitsPerSecond, 8d, 8.01d);
    }
}

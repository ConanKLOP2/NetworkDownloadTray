using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.NetworkInformation;
using NetworkDownloadTray.Services;

namespace NetworkDownloadTray.Tests;

public class AllocationBudgetTests
{
    private sealed class Provider : INetworkStatisticsProvider
    {
        public IReadOnlyList<AdapterStatistics> Values = [];
        public IReadOnlyList<AdapterStatistics> Read() => Values;
    }

    private static List<AdapterStatistics> Adapters()
    {
        var list = new List<AdapterStatistics>();
        for (int i = 0; i < 36; i++)
        {
            bool up = i < 16;
            bool real = i == 0;
            list.Add(new($"{{id-{i}}}", real ? "Ethernet" : $"Local Area Connection* {i}",
                real ? "Realtek PCIe GbE Family Controller" : $"Microsoft Wi-Fi Direct Virtual Adapter #{i}",
                real ? NetworkInterfaceType.Ethernet : i % 2 == 0 ? NetworkInterfaceType.Wireless80211 : NetworkInterfaceType.Tunnel,
                up ? OperationalStatus.Up : OperationalStatus.Down, 1000 + i));
        }
        return list;
    }

    private static long PerRead(NetworkSpeedReader reader, int iterations)
    {
        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < iterations; i++) reader.ReadWithDiagnostics();
        return (GC.GetAllocatedBytesForCurrentThread() - before) / iterations;
    }

    [Fact]
    public void SteadyStateReadStaysWithinAllocationBudget()
    {
        var provider = new Provider { Values = Adapters() };
        double clock = 0;
        var reader = new NetworkSpeedReader(provider, () => ++clock);
        for (int i = 0; i < 50; i++) reader.ReadWithDiagnostics();
        long perRead = PerRead(reader, 200);
        // Measured 448 B/tick (was ~11.3 KB before the decision cache); budget has ~25% headroom.
        Assert.True(perRead <= 600, $"allocated {perRead} B per read");
    }

    [Fact]
    public void ReusedRecordsChangeWhenInputsChange()
    {
        var provider = new Provider();
        double clock = 0;
        var reader = new NetworkSpeedReader(provider, () => ++clock);
        var a = new AdapterStatistics("a", "Ethernet", "Realtek", NetworkInterfaceType.Ethernet, OperationalStatus.Up, 100);
        var b = new AdapterStatistics("b", "Wi-Fi", "Intel", NetworkInterfaceType.Wireless80211, OperationalStatus.Up, 100);
        provider.Values = [a, b];
        var first = reader.ReadWithDiagnostics().Diagnostics;
        var second = reader.ReadWithDiagnostics().Diagnostics;
        Assert.Same(first[0], second[0]);
        Assert.Same(first[1], second[1]);
        Assert.NotSame(first, second);

        provider.Values = [a with { BytesReceived = 200 }, b];
        var third = reader.ReadWithDiagnostics().Diagnostics;
        Assert.NotSame(second[0], third[0]);
        Assert.Equal(200, third[0].BytesReceived);
        Assert.Same(second[1], third[1]);

        provider.Values = [a with { BytesReceived = 200, Status = OperationalStatus.Down }, b];
        var fourth = reader.ReadWithDiagnostics().Diagnostics;
        Assert.False(fourth[0].Included);
        Assert.Equal("Status is not Up", fourth[0].ExclusionReason);

        reader.ConfigureAdapters(new Dictionary<string, bool> { ["b"] = false });
        var fifth = reader.ReadWithDiagnostics().Diagnostics;
        Assert.NotSame(fourth[1], fifth[1]);
        Assert.Equal("Exclude", fifth[1].SelectionMode);
        Assert.Equal("Excluded by user", fifth[1].ExclusionReason);

        provider.Values = [a with { BytesReceived = -1 }, b];
        reader.ConfigureAdapters(new Dictionary<string, bool>());
        var sixth = reader.ReadWithDiagnostics().Diagnostics;
        Assert.Equal("Statistics unavailable", sixth[0].ExclusionReason);
        Assert.Equal("Automatic", sixth[1].SelectionMode);

        provider.Values = [a with { Name = "Renamed", BytesReceived = -1 }, b];
        Assert.Equal("Renamed", reader.ReadWithDiagnostics().Diagnostics[0].Name);
        provider.Values = [b];
        Assert.Single(reader.ReadWithDiagnostics().Diagnostics);
    }

    private static readonly string[] OldMarkers = ["Virtual", "WAN Miniport", "WFP", "Filter",
        "QoS Packet Scheduler", "Network Monitor", "Wi-Fi Direct", "Loopback", "Bluetooth",
        "Kernel Debug", "VMware", "VirtualBox", "Hyper-V", "TAP-Windows", "WireGuard"];

    // Copy of the pre-optimization implementation.
    private static string Old(string name, string description, NetworkInterfaceType type,
        OperationalStatus status, bool? userOverride)
    {
        if (status != OperationalStatus.Up) return "Status is not Up";
        if (userOverride.HasValue) return userOverride.Value ? "" : "Excluded by user";
        if (type is not (NetworkInterfaceType.Ethernet or NetworkInterfaceType.FastEthernetT
            or NetworkInterfaceType.GigabitEthernet or NetworkInterfaceType.Wireless80211))
            return "Interface type excluded";
        string identity = name + " " + description;
        return OldMarkers.Any(x => identity.Contains(x, StringComparison.OrdinalIgnoreCase))
            ? "Virtual/filter interface (heuristic)" : "";
    }

    [Fact]
    public void FilterMatchesOldImplementationForAllCombinations()
    {
        var texts = new List<string> { "", "Ethernet", "Realtek", "WAN", "Miniport", "Wi-Fi", "Direct", "QoS", "Packet Scheduler",
            "Network", "Monitor", "Kernel", "Debug", "my VMWARE nic", "virtualbox host", "hyper-v switch", "wireguard", new string('x', 600) };
        texts.AddRange(OldMarkers);
        texts.AddRange(OldMarkers.Select(m => m.ToLowerInvariant()));
        texts.AddRange(OldMarkers.Select(m => "a" + m + "z"));
        // Markers that contain a space, split across the name/description join.
        foreach (var m in OldMarkers.Where(m => m.Contains(' ')))
        {
            int s = m.IndexOf(' ');
            texts.Add(m[..s]);
            texts.Add(m[(s + 1)..]);
            texts.Add("pre " + m[..s]);
            texts.Add(m[(s + 1)..] + " post");
        }
        var types = Enum.GetValues<NetworkInterfaceType>();
        var statuses = Enum.GetValues<OperationalStatus>();
        bool?[] overrides = [null, true, false];
        int checkedCount = 0;
        foreach (var name in texts)
            foreach (var desc in texts)
            {
                foreach (var type in new[] { NetworkInterfaceType.Ethernet, NetworkInterfaceType.Wireless80211 })
                    Assert.Equal(Old(name, desc, type, OperationalStatus.Up, null),
                        AdapterFilter.GetExclusionReason(name, desc, type, OperationalStatus.Up, null));
                checkedCount++;
            }
        foreach (var type in types)
            foreach (var status in statuses)
                foreach (var ov in overrides)
                    foreach (var (n, d) in new[] { ("Ethernet", "Realtek"), ("Wi-Fi", "Virtual"), ("WAN", "Miniport (IP)"), ("Wi-Fi", "Direct") })
                        Assert.Equal(Old(n, d, type, status, ov), AdapterFilter.GetExclusionReason(n, d, type, status, ov));
        Assert.True(checkedCount > 1000);
    }
}

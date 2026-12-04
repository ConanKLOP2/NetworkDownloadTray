using System.Collections.Generic;
using System.Linq;
using System.Net.NetworkInformation;
using System.Threading;
using NetworkDownloadTray.Services;

namespace NetworkDownloadTray.Tests;

public class ReaderTests
{
    private sealed class Provider : INetworkStatisticsProvider
    {
        public int Calls;
        public IReadOnlyList<AdapterStatistics> Values = [];
        public bool Fail;
        public IReadOnlyList<AdapterStatistics> Read()
        {
            Calls++;
            if (Fail) throw new NetworkInformationException();
            return Values;
        }
    }

    [Fact]
    public void ReadsOncePerSampleAndDoesNotCountVirtualDuplicates()
    {
        var provider = new Provider();
        double clock = 1;
        var reader = new NetworkSpeedReader(provider, () => clock);
        provider.Values = [
            new("wifi","Wi-Fi","Intel wireless",NetworkInterfaceType.Wireless80211,OperationalStatus.Up,100),
            new("filter","Wi-Fi WFP","Virtual Filter",NetworkInterfaceType.Wireless80211,OperationalStatus.Up,100)];
        Assert.True(reader.ReadWithDiagnostics().Snapshot.IsMeasuring);
        clock++;
        provider.Values = [
            provider.Values[0] with { BytesReceived = 1000100 },
            provider.Values[1] with { BytesReceived = 1000100 }];
        var result = reader.ReadWithDiagnostics();
        Assert.Equal(8d, result.Snapshot.MegabitsPerSecond);
        Assert.Equal(2, provider.Calls);
        Assert.False(result.Diagnostics[1].Included);
        reader.ConfigureAdapters(new Dictionary<string,bool> { ["wifi"] = false });
        Assert.False(reader.ReadWithDiagnostics().Snapshot.IsAvailable);
    }

    [Fact]
    public void DescriptionAndSelectionModeFollowOverrides()
    {
        var provider = new Provider();
        double clock = 1;
        var reader = new NetworkSpeedReader(provider, () => clock);
        provider.Values = [
            new("wifi","Wi-Fi","Intel wireless",NetworkInterfaceType.Wireless80211,OperationalStatus.Up,100),
            new("lan","Ethernet","Realtek LAN",NetworkInterfaceType.Ethernet,OperationalStatus.Up,100),
            new("vpn","VPN","Virtual Ethernet",NetworkInterfaceType.Ethernet,OperationalStatus.Up,100)];
        var result = reader.ReadWithDiagnostics();
        Assert.Equal("2 included adapters", result.Snapshot.AdapterDescription);
        Assert.All(result.Diagnostics, x => Assert.Equal("Automatic", x.SelectionMode));
        reader.ConfigureAdapters(new Dictionary<string, bool> { ["wifi"] = false, ["vpn"] = true });
        result = reader.ReadWithDiagnostics();
        Assert.Equal("2 included adapters", result.Snapshot.AdapterDescription);
        Assert.Equal(["Exclude", "Automatic", "Include"], result.Diagnostics.Select(x => x.SelectionMode));
        reader.ConfigureAdapters(new Dictionary<string, bool> { ["lan"] = false });
        result = reader.ReadWithDiagnostics();
        Assert.Equal("Intel wireless", result.Snapshot.AdapterDescription);
        Assert.True(result.Snapshot.IsMeasuring);
    }

    [Fact]
    public void ResetBetweenReadsStartsNewBaseline()
    {
        var provider = new Provider();
        double clock = 1;
        var reader = new NetworkSpeedReader(provider, () => clock);
        provider.Values = [new("wifi","Wi-Fi","Intel",NetworkInterfaceType.Wireless80211,OperationalStatus.Up,100)];
        reader.ReadWithDiagnostics();
        reader.Reset();
        clock++;
        provider.Values = [provider.Values[0] with { BytesReceived = 99999999 }];
        Assert.True(reader.ReadWithDiagnostics().Snapshot.IsMeasuring);
        clock++;
        provider.Values = [provider.Values[0] with { BytesReceived = 100999999 }];
        Assert.Equal(8d, reader.ReadWithDiagnostics().Snapshot.MegabitsPerSecond);
    }

    [Fact]
    public void ProviderFailureAndUnreadableCounterRecoverWithoutSpikes()
    {
        var provider = new Provider { Fail = true };
        var reader = new NetworkSpeedReader(provider, () => 1);
        Assert.False(reader.ReadWithDiagnostics().Snapshot.IsAvailable);
        provider.Fail = false;
        provider.Values = [new("wifi","Wi-Fi","Intel",NetworkInterfaceType.Wireless80211,OperationalStatus.Up,null)];
        var result = reader.ReadWithDiagnostics();
        Assert.False(result.Diagnostics[0].Included);
        Assert.Equal("Statistics unavailable", result.Diagnostics[0].ExclusionReason);
        provider.Values = [provider.Values[0] with { BytesReceived = 99999999 }];
        Assert.True(reader.ReadWithDiagnostics().Snapshot.IsMeasuring);
    }

    [Fact]
    public void FailureBetweenGoodReadsDropsTheOldBaseline()
    {
        var provider = new Provider();
        double clock = 1;
        var reader = new NetworkSpeedReader(provider, () => clock);
        provider.Values = [new("wifi","Wi-Fi","Intel",NetworkInterfaceType.Wireless80211,OperationalStatus.Up,100)];
        reader.ReadWithDiagnostics();
        clock = 2; provider.Fail = true;
        var failed = reader.ReadWithDiagnostics();
        Assert.False(failed.Snapshot.IsAvailable);
        Assert.False(failed.Snapshot.IsMeasuring);
        Assert.Equal("Network statistics unavailable", failed.Snapshot.AdapterDescription);
        Assert.Empty(failed.Diagnostics);
        clock = 3; provider.Fail = false;
        provider.Values = [provider.Values[0] with { BytesReceived = 99999999 }];
        var recovered = reader.ReadWithDiagnostics().Snapshot;
        Assert.True(recovered.IsMeasuring);
        Assert.Equal(0d, recovered.MegabitsPerSecond);
        clock = 4;
        provider.Values = [provider.Values[0] with { BytesReceived = 100999999 }];
        Assert.Equal(8d, reader.ReadWithDiagnostics().Snapshot.MegabitsPerSecond);
    }

    // The only test of the real clock: every other one injects it.
    [Fact]
    public void DefaultClockCountsSeconds()
    {
        var provider = new Provider();
        var reader = new NetworkSpeedReader(provider);
        provider.Values = [new("wifi","Wi-Fi","Intel",NetworkInterfaceType.Wireless80211,OperationalStatus.Up,100)];
        Assert.True(reader.ReadWithDiagnostics().Snapshot.IsMeasuring);
        Thread.Sleep(100);
        provider.Values = [provider.Values[0] with { BytesReceived = 1000100 }];
        var sample = reader.ReadWithDiagnostics().Snapshot;
        Assert.False(sample.IsMeasuring);
        // 8 megabits over at least ~50 ms and at most the 10 s window.
        Assert.InRange(sample.MegabitsPerSecond, 0.8, 160);
    }

    [Fact]
    public void UnchangedAdapterReusesItsRecordAndARemovedOneIsForgotten()
    {
        var provider = new Provider();
        var reader = new NetworkSpeedReader(provider, () => 1);
        AdapterStatistics a = new("a","Wi-Fi","Intel",NetworkInterfaceType.Wireless80211,OperationalStatus.Up,100);
        AdapterStatistics b = new("b","Ethernet","Realtek",NetworkInterfaceType.Ethernet,OperationalStatus.Up,100);
        provider.Values = [a, b];
        var first = reader.ReadWithDiagnostics().Diagnostics;
        provider.Values = [b];
        var second = reader.ReadWithDiagnostics().Diagnostics;
        var third = reader.ReadWithDiagnostics().Diagnostics;
        Assert.Same(first[1], second[0]);
        Assert.Same(second[0], third[0]);
        provider.Values = [a, b];
        var back = reader.ReadWithDiagnostics().Diagnostics;
        Assert.NotSame(first[0], back[0]); // the cache must not keep adapters that disappeared
        Assert.Equal(first[0], back[0]);
    }
}

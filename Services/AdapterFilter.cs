using System.Net.NetworkInformation;

namespace NetworkDownloadTray.Services;

public static class AdapterFilter
{
    private static readonly string[] Markers = ["Virtual", "WAN Miniport", "WFP", "Filter",
        "QoS Packet Scheduler", "Network Monitor", "Wi-Fi Direct", "Loopback", "Bluetooth",
        "Kernel Debug", "VMware", "VirtualBox", "Hyper-V", "TAP-Windows", "WireGuard"];

    public static string GetExclusionReason(string name, string description, NetworkInterfaceType type,
        OperationalStatus status, bool? userOverride = null)
    {
        if (status != OperationalStatus.Up) return "Status is not Up";
        if (userOverride.HasValue) return userOverride.Value ? "" : "Excluded by user";
        if (type is not (NetworkInterfaceType.Ethernet or NetworkInterfaceType.FastEthernetT
            or NetworkInterfaceType.GigabitEthernet or NetworkInterfaceType.Wireless80211))
            return "Interface type excluded";
        return IsVirtual(name, description) ? "Virtual/filter interface (heuristic)" : "";
    }

    // Exact semantics of searching name + " " + description, without allocating for normal-length identities.
    private static bool IsVirtual(string name, string description)
    {
        name ??= ""; description ??= "";
        int length = name.Length + 1 + description.Length;
        Span<char> buffer = length <= 512 ? stackalloc char[512] : new char[length];
        name.CopyTo(buffer);
        buffer[name.Length] = ' ';
        description.CopyTo(buffer[(name.Length + 1)..]);
        ReadOnlySpan<char> identity = buffer[..length];
        foreach (var marker in Markers)
            if (identity.Contains(marker, StringComparison.OrdinalIgnoreCase)) return true;
        return false;
    }
}

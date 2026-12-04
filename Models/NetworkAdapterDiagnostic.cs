using System.Net.NetworkInformation;

namespace NetworkDownloadTray.Models;

public sealed record NetworkAdapterDiagnostic(string Name, string Description, NetworkInterfaceType Type, OperationalStatus Status, bool Included, long? BytesReceived, string ExclusionReason)
{
    public string Id { get; init; } = string.Empty;
    public string SelectionMode { get; init; } = "Automatic";
}

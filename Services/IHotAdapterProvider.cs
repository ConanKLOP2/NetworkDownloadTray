namespace NetworkDownloadTray.Services;

// Optional provider capability: the reader names the adapters that feed the speed so the provider can poll only those.
internal interface IHotAdapterProvider
{
    void SetHotAdapters(IReadOnlyCollection<string> ids);
    bool LastReadWasFull { get; }
}

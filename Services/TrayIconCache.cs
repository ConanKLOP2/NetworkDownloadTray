namespace NetworkDownloadTray.Services;

// What the shell currently shows. A push that throws leaves the cache dirty, so the next Apply retries it.
internal sealed class TrayIconCache
{
    private (string Text, int Size, bool Light, uint? Contrast)? _shown;

    public bool IsDirty => _shown is null;

    public void Invalidate() => _shown = null;

    public void Apply(string text, int size, bool light, Action<string, int, bool> push, uint? contrast = null)
    {
        if (_shown == (text, size, light, contrast)) return;
        _shown = null;
        push(text, size, light);
        _shown = (text, size, light, contrast);
    }
}

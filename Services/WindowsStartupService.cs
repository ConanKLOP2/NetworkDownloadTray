using System.IO;

namespace NetworkDownloadTray.Services;

public sealed class WindowsStartupService
{
    private readonly IStartupStore _store;
    private readonly Func<string?> _processPath;
    private readonly Func<string, bool> _fileExists;
    public WindowsStartupService(IStartupStore? store = null, Func<string?>? processPath = null,
        Func<string, bool>? fileExists = null)
    {
        _store = store ?? new RegistryStartupStore();
        _processPath = processPath ?? (() => Environment.ProcessPath);
        _fileExists = fileExists ?? File.Exists;
    }
    public string? RegisteredCommand => _store.Read();
    // The Run value is shared with other copies of the app, so only an entry for this EXE counts as enabled.
    public bool IsEnabled() => RegisteredCommand is { } command && IsThisCopy(command);
    internal bool IsThisCopy(string command)
    {
        string text = command.Trim();
        if (text.StartsWith('"'))
        {
            int end = text.IndexOf('"', 1);
            text = end < 0 ? text[1..] : text[1..end];
        }
        else if (text.IndexOf(".exe", StringComparison.OrdinalIgnoreCase) is >= 0 and var exe) text = text[..(exe + 4)];
        return text.Length > 0 && string.Equals(text, _processPath(), StringComparison.OrdinalIgnoreCase);
    }
    public void SetEnabled(bool enabled)
    {
        if (!enabled) { if (IsEnabled()) _store.Write(null); return; }
        string path = _processPath() ?? throw new InvalidOperationException("Process path is unavailable.");
        if (!Path.IsPathFullyQualified(path) || !_fileExists(path) ||
            !path.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(Path.GetFileName(path), "dotnet.exe", StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("Start the published NetworkDownloadTray.exe before enabling startup.");
        _store.Write($"\"{path}\"");
    }
}

using System.Text.Json;
using System.IO;
using NetworkDownloadTray.Models;

namespace NetworkDownloadTray.Services;

public sealed class SettingsService
{
    private static readonly JsonSerializerOptions Options = new() { WriteIndented = true };
    private readonly string _filePath;
    public SettingsService(string? filePath = null) => _filePath = Path.GetFullPath(filePath ?? Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "NetworkDownloadTray", "settings.json"));

    internal string FilePath => _filePath;

    // Set when the file could not be read, or was corrupt and could not be backed up: the caller then holds defaults
    // that must not replace it.
    private bool _loadFailed;

    public AppSettings Load()
    {
        _loadFailed = false;
        try
        {
            if (!File.Exists(_filePath)) return new AppSettings();
            var settings = JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(_filePath)) ?? new AppSettings();
            settings.AdapterOverrides ??= new();
            return settings;
        }
        catch (JsonException ex)
        {
            AppLog.Error("Load settings (corrupt file)", ex);
            _loadFailed = !TryBackupCorruptFile();
            return new AppSettings();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            AppLog.Error("Load settings", ex);
            _loadFailed = true;
            return new AppSettings();
        }
    }

    private bool TryBackupCorruptFile()
    {
        try { File.Copy(_filePath, _filePath + ".corrupt", overwrite: true); return true; }
        catch (Exception ex) { AppLog.Error("Back up corrupt settings file", ex); return false; }
    }

    public void Save(AppSettings settings)
    {
        if (_loadFailed) throw new IOException("The settings file could not be read or backed up, so saving is disabled to keep it intact. " +
            "Restart Network Download Tray and try again.");
        Directory.CreateDirectory(Path.GetDirectoryName(_filePath)!);
        string temporary = _filePath + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            byte[] data = JsonSerializer.SerializeToUtf8Bytes(settings, Options);
            using (var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                stream.Write(data);
                stream.Flush(flushToDisk: true);
            }
            File.Move(temporary, _filePath, overwrite: true);
        }
        finally
        {
            try { if (File.Exists(temporary)) File.Delete(temporary); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            { AppLog.Error("Remove temporary settings file", ex); }
        }
    }
}

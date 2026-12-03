using System.IO;

namespace NetworkDownloadTray.Services;

public static class AppLog
{
    private static readonly object Gate = new();
    private static readonly Dictionary<string, DateTime> LastWrites = new();
    // Tests redirect this so they never write into the user's real log.
    internal static string Folder { get; set; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "NetworkDownloadTray");

    public static void Error(string operation, Exception exception)
    {
        lock (Gate)
        {
            // Rate-limit each operation separately (callers pass constant names) and keep the log bounded.
            if (LastWrites.TryGetValue(operation, out var last) && DateTime.UtcNow - last < TimeSpan.FromSeconds(5)) return;
            LastWrites[operation] = DateTime.UtcNow;
            try
            {
                Directory.CreateDirectory(Folder);
                string path = Path.Combine(Folder, "app.log");
                if (File.Exists(path) && new FileInfo(path).Length > 256 * 1024)
                    File.Move(path, path + ".previous", true);
                File.AppendAllText(path, $"{DateTime.UtcNow:O} {operation}: {exception}\n");
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
    }
}

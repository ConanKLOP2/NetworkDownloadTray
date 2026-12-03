using System;
using System.IO;
using NetworkDownloadTray.Models;
using NetworkDownloadTray.Services;

namespace NetworkDownloadTray.Tests;

public class SettingsServiceTests
{
    [Fact]
    public void FailedSaveDoesNotLeaveTemporaryFile()
    {
        string directory = Path.Combine(Path.GetTempPath(), "NetworkDownloadTrayTests", Guid.NewGuid().ToString("N"));
        string target = Path.Combine(directory, "settings.json");
        Directory.CreateDirectory(target);
        try
        {
            var service = new SettingsService(target);
            Exception? error = Record.Exception(() => service.Save(new AppSettings()));
            Assert.True(error is IOException or UnauthorizedAccessException,
                "Saving over a directory must report a filesystem error.");
            Assert.Empty(Directory.GetFiles(directory));
            Assert.True(Directory.Exists(target));
        }
        finally { Directory.Delete(target); Directory.Delete(directory); }
    }

    [Fact]
    public void LockedFileAtLoadIsNeverOverwritten()
    {
        string directory = Path.Combine(Path.GetTempPath(), "NetworkDownloadTrayTests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        string file = Path.Combine(directory, "settings.json");
        try
        {
            var service = new SettingsService(file);
            service.Save(new AppSettings { StartMinimizedToTray = true, AdapterOverrides = new() { ["adapter-id"] = false } });
            byte[] before = File.ReadAllBytes(file);
            AppSettings defaults;
            using (new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.None))
                defaults = service.Load();
            Assert.Empty(defaults.AdapterOverrides);

            // The lock is gone, but the in-memory settings are still defaults.
            Assert.Throws<IOException>(() => service.Save(defaults));
            Assert.Equal(before, File.ReadAllBytes(file));
            Assert.Single(Directory.GetFiles(directory));

            AppSettings reloaded = service.Load();
            Assert.False(reloaded.AdapterOverrides["adapter-id"]);
            service.Save(reloaded);
        }
        finally { Directory.Delete(directory, recursive: true); }
    }

    [Fact]
    public void CorruptFileIsBackedUpAndDefaultsReturned()
    {
        string directory = Path.Combine(Path.GetTempPath(), "NetworkDownloadTrayTests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        string file = Path.Combine(directory, "settings.json");
        try
        {
            var service = new SettingsService(file);
            byte[] first = [0x7B, 0x62, 0x72, 0x6F, 0x6B, 0x65, 0x6E];
            File.WriteAllBytes(file, first);
            AppSettings loaded = service.Load();
            Assert.False(loaded.StartMinimizedToTray);
            Assert.Equal(first, File.ReadAllBytes(file + ".corrupt"));
            Assert.Equal(first, File.ReadAllBytes(file));

            byte[] second = [0x5B, 0x31, 0x2C];
            File.WriteAllBytes(file, second);
            service.Load();
            Assert.Equal(second, File.ReadAllBytes(file + ".corrupt"));
        }
        finally { Directory.Delete(directory, recursive: true); }
    }

    [Fact]
    public void ValidFileIsNotBackedUp()
    {
        string directory = Path.Combine(Path.GetTempPath(), "NetworkDownloadTrayTests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        string file = Path.Combine(directory, "settings.json");
        try
        {
            var service = new SettingsService(file);
            service.Save(new AppSettings { StartMinimizedToTray = true });
            byte[] before = File.ReadAllBytes(file);
            Assert.True(service.Load().StartMinimizedToTray);
            Assert.Equal(before, File.ReadAllBytes(file));
            Assert.False(File.Exists(file + ".corrupt"));
        }
        finally { Directory.Delete(directory, recursive: true); }
    }

    [Fact]
    public void MissingCorruptAndSavedSettingsAreHandled()
    {
        string directory = Path.Combine(Path.GetTempPath(), "NetworkDownloadTrayTests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        string file = Path.Combine(directory, "settings.json");
        try
        {
            var service = new SettingsService(file);
            Assert.False(service.Load().StartMinimizedToTray);
            File.WriteAllText(file, "{broken");
            Assert.False(service.Load().StartMinimizedToTray);
            service.Save(new AppSettings { StartMinimizedToTray = true, AdapterOverrides = new() { ["adapter-id"] = false } });
            Assert.True(service.Load().StartMinimizedToTray);
            Assert.False(service.Load().AdapterOverrides["adapter-id"]);
            Assert.Equal(2, Directory.GetFiles(directory).Length);
        }
        finally { Directory.Delete(directory, recursive: true); }
    }
}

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

    // Users' existing settings live here. Only the path is read: nothing touches the real file.
    [Fact]
    public void DefaultFileIsInTheRoamingProfile() => Assert.Equal(Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "NetworkDownloadTray", "settings.json"),
        new SettingsService().FilePath);

    // A fresh install has no settings folder yet.
    [Fact]
    public void SaveCreatesTheMissingFolder() => InTemporaryDirectory((directory, _) =>
    {
        string file = Path.Combine(directory, "new", "nested", "settings.json");
        new SettingsService(file).Save(new AppSettings { StartMinimizedToTray = true });
        Assert.True(new SettingsService(file).Load().StartMinimizedToTray);
    });

    [Fact]
    public void CorruptFileThatCannotBeBackedUpIsNeverOverwritten() => InTemporaryDirectory((_, file) =>
    {
        File.WriteAllText(file, "{broken");
        Directory.CreateDirectory(file + ".corrupt"); // the backup target cannot be written
        var service = new SettingsService(file);
        AppSettings loaded = service.Load();
        Assert.False(loaded.StartMinimizedToTray);
        Assert.Empty(loaded.AdapterOverrides);
        Assert.Throws<IOException>(() => service.Save(loaded));
        Assert.Equal("{broken", File.ReadAllText(file));

        // Once the backup can be written, the next load keeps a copy and saving works again.
        Directory.Delete(file + ".corrupt");
        service.Save(service.Load());
        Assert.Equal("{broken", File.ReadAllText(file + ".corrupt"));
        Assert.NotEqual("{broken", File.ReadAllText(file));
    });

    // The holder allows writing but not deleting: an in-place write would succeed, replacing the file cannot.
    [Fact]
    public void SaveReplacesTheFileAndNeverRewritesItInPlace() => InTemporaryDirectory((directory, file) =>
    {
        var service = new SettingsService(file);
        service.Save(new AppSettings { StartMinimizedToTray = true });
        byte[] before = File.ReadAllBytes(file);
        using (new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
        {
            Exception? error = Record.Exception(() => service.Save(new AppSettings()));
            Assert.True(error is IOException or UnauthorizedAccessException, $"Expected a filesystem error, got {error}.");
        }
        Assert.Equal(before, File.ReadAllBytes(file));
        Assert.Single(Directory.GetFiles(directory));
    });

    [Fact]
    public void NullContentLoadsAsUsableSettings() => InTemporaryDirectory((_, file) =>
    {
        var service = new SettingsService(file);
        File.WriteAllText(file, """{"AdapterOverrides":null,"StartMinimizedToTray":true}""");
        AppSettings loaded = service.Load();
        Assert.True(loaded.StartMinimizedToTray);
        Assert.NotNull(loaded.AdapterOverrides);
        Assert.Empty(loaded.AdapterOverrides);

        File.WriteAllText(file, "null");
        loaded = service.Load();
        Assert.NotNull(loaded);
        Assert.NotNull(loaded.AdapterOverrides);
        Assert.True(loaded.ShowDiagnostics);
    });

    [Fact]
    public void EverySettingSurvivesSaveAndLoad() => InTemporaryDirectory((_, file) =>
    {
        // Every value differs from its default.
        new SettingsService(file).Save(new AppSettings
        {
            AdapterOverrides = new() { ["included"] = true, ["excluded"] = false },
            AutoStartWithWindows = true, StartMinimizedToTray = true, ShowDiagnostics = false
        });
        AppSettings loaded = new SettingsService(file).Load();
        Assert.True(loaded.AdapterOverrides["included"]);
        Assert.False(loaded.AdapterOverrides["excluded"]);
        Assert.True(loaded.AutoStartWithWindows);
        Assert.True(loaded.StartMinimizedToTray);
        Assert.False(loaded.ShowDiagnostics);
    });

    private static void InTemporaryDirectory(Action<string, string> body)
    {
        string directory = Path.Combine(Path.GetTempPath(), "NetworkDownloadTrayTests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        try { body(directory, Path.Combine(directory, "settings.json")); }
        finally { Directory.Delete(directory, recursive: true); }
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

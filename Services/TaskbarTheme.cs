using System.Drawing;
using System.IO;
using System.Runtime.InteropServices;
using System.Security;
using Microsoft.Win32;

namespace NetworkDownloadTray.Services;

// Taskbar (system) theme, not the app theme. Read only; anything unexpected means the dark default.
internal static class TaskbarTheme
{
    private const string Key = @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize";

    // Only a REG_DWORD of 1 (boxed as int) selects the light taskbar.
    internal static bool IsLight(object? value) => value is 1;

    // The system (taskbar) value, not AppsUseLightTheme.
    internal static bool IsLightTaskbar(Func<string, object?> readValue) => IsLight(readValue("SystemUsesLightTheme"));

    private const uint GetHighContrast = 0x42, HighContrastOn = 1;

    [StructLayout(LayoutKind.Sequential)]
    private struct HighContrast { public uint Size, Flags; public IntPtr Scheme; }

    [DllImport("user32.dll", EntryPoint = "SystemParametersInfoW")]
    private static extern bool SystemParametersInfo(uint action, uint size, ref HighContrast value, uint update);

    internal static uint? ContrastColor(uint flags, int windowText) =>
        (flags & HighContrastOn) != 0 ? 0xFF000000u | (uint)windowText : null;

    // Under High Contrast the digits take the system text colour; null otherwise. Asked from Windows directly
    // because WPF's cached SystemParameters may not be refreshed while no window exists.
    public static uint? ReadContrastColor()
    {
        var value = new HighContrast { Size = (uint)Marshal.SizeOf<HighContrast>() };
        return SystemParametersInfo(GetHighContrast, value.Size, ref value, 0)
            ? ContrastColor(value.Flags, SystemColors.WindowText.ToArgb()) : null;
    }

    public static bool ReadIsLight()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(Key, false);
            return IsLightTaskbar(name => key?.GetValue(name));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or SecurityException)
        {
            AppLog.Error("Read taskbar theme", ex);
            return false;
        }
    }
}

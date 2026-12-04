namespace NetworkDownloadTray.Services;

public static class DownloadSpeedCalculator
{
    public static string FormatMegabits(double megabitsPerSecond) =>
        Math.Round(double.IsFinite(megabitsPerSecond) ? Math.Max(0, megabitsPerSecond) : 0,
            MidpointRounding.AwayFromZero).ToString("0", System.Globalization.CultureInfo.InvariantCulture);
}

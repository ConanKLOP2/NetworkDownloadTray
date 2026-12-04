using NetworkDownloadTray.Services;

namespace NetworkDownloadTray.Tests;

public sealed class DownloadSpeedCalculatorTests
{
    [Theory]
    [InlineData(0, "0")]
    [InlineData(302.49, "302")]
    [InlineData(302.5, "303")]
    [InlineData(-5, "0")]
    [InlineData(double.NaN, "0")]
    [InlineData(double.PositiveInfinity, "0")]
    [InlineData(double.NegativeInfinity, "0")]
    public void FormatsWithoutDecimals(double value, string expected)
    {
        Assert.Equal(expected, DownloadSpeedCalculator.FormatMegabits(value));
    }
}

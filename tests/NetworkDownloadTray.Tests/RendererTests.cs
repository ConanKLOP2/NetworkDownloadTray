using System;
using System.Diagnostics;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using NetworkDownloadTray.Services;

namespace NetworkDownloadTray.Tests;

public class RendererTests
{
    [Theory]
    [InlineData("0",16)] [InlineData("46",16)] [InlineData("403",16)] [InlineData("9999",16)]
    [InlineData("...",16)] [InlineData("-",16)] [InlineData("88",20)] [InlineData("999",24)]
    [InlineData("8888",32)] [InlineData("46",48)] [InlineData("46",64)]
    public void EncodedAlphaAndMaskMatchEveryPixel(string text, int size)
    {
        bool[,] pixels = TrayIconRenderer.RenderPixels(text, size);
        byte[] ico = TrayIconRenderer.EncodeIco(text, size);
        int stride = ((size + 31) / 32) * 4;
        int maskStart = 62 + size * size * 4;
        Assert.Equal(1, BitConverter.ToUInt16(ico, 2));
        Assert.Equal(size, ico[6]);
        Assert.Equal(maskStart + stride * size, ico.Length);
        int lit = 0;
        for (int y = 0; y < size; y++)
        for (int x = 0; x < size; x++)
        {
            int row = size - 1 - y;
            byte alpha = ico[62 + (row * size + x) * 4 + 3];
            bool transparent = (ico[maskStart + row * stride + x / 8] & (0x80 >> (x % 8))) != 0;
            Assert.Equal(pixels[y,x] ? 255 : 0, alpha);
            Assert.Equal(!pixels[y,x], transparent);
            if (pixels[y,x]) lit++;
        }
        Assert.True(lit > 0);
        Assert.False(pixels[0,0]);
        using var icon = TrayIconRenderer.Create(text, size);
        using var bitmap = icon.ToBitmap();
        Assert.Equal(size, bitmap.Width);
        Assert.Equal(0, bitmap.GetPixel(0,0).A);
    }

    // Golden hashes: output must stay byte-identical.
    // "0" and "403" were re-captured when the 5-wide zero lost its diagonal slash.
    [Theory]
    [InlineData("0", 16, "8B5479FA26940DC4EB607A4E66EADE788EB01DD6783EBEFFB8B0D219B7C7D9DE")]
    [InlineData("46", 16, "589E4BFE4A892F13615B8AAB64D1A590C2D20754307EC8E7A7BE136D2208A9C6")]
    // 403@16 re-captured for the 4x7 three-digit font; 88@20 and 999@24 for the even-stroke 20/24 px layouts.
    [InlineData("403", 16, "64E44E620FBE4D84D4B4BFF85FC476FF5794CEDEA6A323D77169485E542EEB1A")]
    [InlineData("9999", 16, "244D2561967468191D96A85B6D9351ED3B451154C8ECB399229890A3B8CE0016")]
    [InlineData("...", 16, "976FFC2FBF4E74591C12C2F60129E445BF154FA2F45E21E8AB3F1BE57968C1BC")]
    [InlineData("-", 16, "50288D5765296F994537906E448CFCA07B1B49316236D3281D77D2496FE288CB")]
    [InlineData("88", 20, "1204D7150A1B2A3D4964011A11FA85CBD2D696E60BB2643EF9614D82E454F8D2")]
    [InlineData("999", 24, "A1585E6845AB79D6E4B0232D84315EAE6030EA8F5A5822D9F3DB4E60F8F89262")]
    [InlineData("999", 20, "555DAFD151136A88A8B3D15E8720DCA66EF50F5EA8D237FE27C4B8532ADBD0F7")]
    [InlineData("...", 20, "8CFF4377953D78EFA94293C32CD01DE5A8589CCB92EADBB60F5A6A0BA16F7626")]
    [InlineData("...", 24, "7E4C61B837BE2B8E34DFEEF853EBDD8DCF1C3DA6A0A66FDF4A46336A7D222826")]
    [InlineData("8888", 20, "426DB9C3F2C64905846A27A50D103859242DED8B6F0E1F4482E5EE30AEC51C74")]
    [InlineData("8888", 24, "A5E64FFD11D9E868D080CC3CCC3A79C543A0EF822F5F08BFDF779A4E8983F968")]
    [InlineData("8888", 32, "24302F57B23B92D55B4CB25C621F8C84E498EB6173F5F3A2FAE29C1F92356B8F")]
    [InlineData("46", 48, "CD821327B0B24574B25ECD4F67EA285B9F42BCAA2779E628C0C1ED5CCCC6E910")]
    [InlineData("46", 64, "2395CCF91F07936EC6204E98C140A6A18D5257CF8632EBB5252C92E8BB6D8D68")]
    public void EncodedIcoMatchesGoldenHash(string text, int size, string sha256) =>
        Assert.Equal(sha256, Convert.ToHexString(SHA256.HashData(TrayIconRenderer.EncodeIco(text, size))));

    // Light-taskbar variant: same pixels, dark amber instead of yellow.
    [Theory]
    [InlineData("46", 16, "D5A24327132F943753A1F929BE728BFB909BBF1658DCB628ED8BF4F0541BDC88")]
    [InlineData("403", 16, "C75FE15A082B96939E75C820292D3FC9E39E1B5A76FCFD81442526F88624B847")]
    [InlineData("9999", 16, "CEC10401BA9B295C057496D9A49401DDBC490401676EBDA6717E4AB3B23EE814")]
    [InlineData("88", 20, "99C14604990D723153E69241BF6CB3F69EF08D4618E87F522837F6587609A197")]
    [InlineData("999", 20, "DFFE2520186ACB49DAE73660182A96C5C1BCC84BBE3995958EFA7F7EDA4C3E92")]
    [InlineData("999", 24, "109DD5E98A7DBD1BE9EF0650A51B582C0DDE753277AC465D876CC8A7ADC9C56A")]
    [InlineData("8888", 32, "D63A2E7A33443B09BEAFA8DF67621FCE34502A03363EBB6A2A976C009FD3BC98")]
    public void LightTaskbarIcoMatchesGoldenHash(string text, int size, string sha256) =>
        Assert.Equal(sha256, Convert.ToHexString(SHA256.HashData(TrayIconRenderer.EncodeIco(text, size, lightTaskbar: true))));

    // Every digit of the three fonts, row by row, as drawn on the 16 px canvas: 5-wide (one digit),
    // 4-wide (three digits) and 3-wide (four digits).
    [Theory]
    [InlineData('0', "11111 10001 10001 10001 10001 10001 11111", "1111 1001 1001 1001 1001 1001 1111", "111 101 101 101 101 101 111")]
    [InlineData('1', "00100 01100 00100 00100 00100 00100 01110", "0010 0110 0010 0010 0010 0010 0111", "010 110 010 010 010 010 111")]
    [InlineData('2', "11110 00001 00001 01110 10000 10000 11111", "1110 0001 0001 0110 1000 1000 1111", "110 001 001 010 100 100 111")]
    [InlineData('3', "11110 00001 00001 01110 00001 00001 11110", "1110 0001 0001 0110 0001 0001 1110", "110 001 001 110 001 001 110")]
    [InlineData('4', "10010 10010 10010 11111 00010 00010 00010", "1001 1001 1001 1111 0001 0001 0001", "101 101 101 111 001 001 001")]
    [InlineData('5', "11111 10000 10000 11110 00001 00001 11110", "1111 1000 1000 1110 0001 0001 1110", "111 100 100 110 001 001 110")]
    [InlineData('6', "01110 10000 10000 11110 10001 10001 01110", "0110 1000 1000 1110 1001 1001 0110", "011 100 100 111 101 101 111")]
    [InlineData('7', "11111 00001 00010 00100 01000 01000 01000", "1111 0001 0001 0010 0100 0100 0100", "111 001 001 010 010 100 100")]
    [InlineData('8', "01110 10001 10001 01110 10001 10001 01110", "0110 1001 1001 0110 1001 1001 0110", "111 101 101 111 101 101 111")]
    [InlineData('9', "01110 10001 10001 01111 00001 00001 01110", "0110 1001 1001 0111 0001 0001 0110", "111 101 101 111 001 001 110")]
    public void EveryDigitOfEveryFontIsPinned(char digit, string wide, string medium, string compact)
    {
        AssertGlyphs(new string(digit, 1), wide, left: 5);
        AssertGlyphs(new string(digit, 3), medium, left: 1);
        AssertGlyphs(new string(digit, 4), compact, left: 0);

        static void AssertGlyphs(string text, string glyph, int left)
        {
            string[] rows = glyph.Split(' ');
            string line = string.Join('0', Enumerable.Repeat(0, text.Length).Select(_ => "{0}"));
            var expected = Enumerable.Range(0, 16).Select(y => y is >= 5 and < 12
                ? (new string('0', left) + string.Format(line, rows[y - 5])).PadRight(16, '0')
                : new string('0', 16));
            bool[,] pixels = TrayIconRenderer.RenderPixels(text);
            var actual = Enumerable.Range(0, 16).Select(y =>
                string.Concat(Enumerable.Range(0, 16).Select(x => pixels[y, x] ? '1' : '0')));
            Assert.Equal(string.Join('\n', expected), string.Join('\n', actual));
        }
    }

    [Fact]
    public void ThreeDigitsAt16UseTheFourWideFontWithSpacing()
    {
        int[] expected = [0x318C, 0x4A52, 0x4A52, 0x318C, 0x4A52, 0x4A52, 0x318C];
        bool[,] pixels = TrayIconRenderer.RenderPixels("888");
        for (int y = 0; y < 16; y++)
        {
            int mask = 0;
            for (int x = 0; x < 16; x++)
                if (pixels[y, x]) mask |= 1 << x;
            Assert.Equal(y is >= 5 and < 12 ? expected[y - 5] : 0, mask);
        }
    }

    // (canvas, digits, font width x horizontal scale, gap, left edge) from the layout table.
    [Theory]
    [InlineData(16, 2, 5, 1, 2)] [InlineData(16, 3, 4, 1, 1)] [InlineData(16, 4, 3, 1, 0)]
    [InlineData(20, 2, 8, 2, 1)] [InlineData(20, 3, 5, 2, 0)] [InlineData(20, 4, 4, 1, 0)]
    [InlineData(24, 2, 10, 2, 1)] [InlineData(24, 3, 6, 2, 1)] [InlineData(24, 4, 5, 1, 0)]
    public void GlyphsAreSeparatedByEmptyColumns(int size, int count, int glyphWidth, int gap, int left)
    {
        for (char digit = '0'; digit <= '9'; digit++)
        {
            bool[,] pixels = TrayIconRenderer.RenderPixels(new string(digit, count), size);
            for (int i = 0; i < count; i++)
            {
                int start = left + i * (glyphWidth + gap);
                Assert.True(Enumerable.Range(start, glyphWidth).Any(x => ColumnLit(pixels, x)), $"glyph {i} of {digit}");
                if (i == 0) continue;
                for (int x = start - gap; x < start; x++) Assert.False(ColumnLit(pixels, x), $"gap column {x} of {digit}");
            }
        }
    }

    private static bool ColumnLit(bool[,] pixels, int x) => Enumerable.Range(0, pixels.GetLength(0)).Any(y => pixels[y, x]);

    // The canvas is enlarged by a whole factor and centred: 28 = 24 + a 2 px border, 36 = 16 x 2 + 2.
    [Theory]
    [InlineData(28, 24, 1, 2)] [InlineData(32, 16, 2, 0)] [InlineData(36, 16, 2, 2)] [InlineData(40, 20, 2, 0)]
    [InlineData(48, 16, 3, 0)] [InlineData(64, 16, 4, 0)] [InlineData(19, 16, 1, 1)]
    public void OtherSizesReplicateABaseCanvas(int size, int canvas, int factor, int offset)
    {
        bool[,] logical = TrayIconRenderer.RenderPixels("403", canvas), pixels = TrayIconRenderer.RenderPixels("403", size);
        for (int y = 0; y < size; y++)
        for (int x = 0; x < size; x++)
        {
            int cx = x - offset, cy = y - offset;
            bool inside = cx >= 0 && cy >= 0 && cx < canvas * factor && cy < canvas * factor;
            Assert.Equal(inside && logical[cy / factor, cx / factor], pixels[y, x]);
        }
    }

    [Fact]
    public void EverySizeRendersEveryValidText()
    {
        string[] texts = ["0", "7", "11", "88", "100", "888", "1000", "8888", "9999", "...", "-"];
        for (int size = 16; size <= 64; size++)
            foreach (var text in texts)
                Assert.Contains(true, TrayIconRenderer.RenderPixels(text, size).Cast<bool>());
        foreach (var invalid in new[] { "", ".", "..", "--", "1.5", "-1", "a" })
            Assert.Throws<ArgumentException>(() => TrayIconRenderer.RenderPixels(invalid));
    }

    // Zero is a plain box: full outline, empty inside (no slash or dot).
    // Cells are in 16px logical coordinates: glyph rows start at y=5, "0" is centered at x=5, "1000" starts at x=0.
    [Theory]
    [InlineData("0", 16, 5, 5)] [InlineData("0", 32, 5, 5)] [InlineData("10", 16, 8, 5)]
    [InlineData("1000", 16, 4, 3)] [InlineData("1000", 16, 8, 3)] [InlineData("1000", 16, 12, 3)] [InlineData("1000", 32, 12, 3)]
    public void ZeroHasOutlineAndEmptyInterior(string text, int size, int left, int width)
    {
        bool[,] pixels = TrayIconRenderer.RenderPixels(text, size);
        int scale = size / 16;
        bool Lit(int x, int y) => pixels[y * scale, x * scale];
        for (int y = 5; y < 12; y++)
        {
            Assert.True(Lit(left, y), $"left edge y={y}");
            Assert.True(Lit(left + width - 1, y), $"right edge y={y}");
        }
        for (int x = left; x < left + width; x++)
        {
            Assert.True(Lit(x, 5), $"top edge x={x}");
            Assert.True(Lit(x, 11), $"bottom edge x={x}");
        }
        for (int y = 6 * scale; y < 11 * scale; y++)
        for (int x = (left + 1) * scale; x < (left + width - 1) * scale; x++)
            Assert.False(pixels[y, x], $"interior pixel ({x},{y}) is lit");
    }

    [Fact]
    public void FourthDigitIsRenderedAndInvalidInputsAreRejected()
    {
        bool[,] pixels = TrayIconRenderer.RenderPixels("8888");
        for (int digit = 0; digit < 4; digit++)
        {
            int lit = 0;
            for (int y = 0; y < 16; y++)
            for (int x = digit * 4; x < digit * 4 + 3; x++)
                if (pixels[y,x]) lit++;
            Assert.True(lit > 0);
        }
        Assert.Throws<ArgumentException>(() => TrayIconRenderer.RenderPixels("12345"));
        Assert.Throws<ArgumentOutOfRangeException>(() => TrayIconRenderer.RenderPixels("1", 8));
        Assert.Equal("9999", TrayIconRenderer.DisplayText(15000, false));
        Assert.Equal("-", TrayIconRenderer.DisplayText(15, false, false));
    }

    [DllImport("user32.dll")] private static extern int GetGuiResources(IntPtr process, int flags);
    [Fact]
    public void RepeatedIconCreationReleasesNativeResources()
    {
        using var process = Process.GetCurrentProcess();
        using (var warmup = TrayIconRenderer.Create("46")) { }
        int before = GetGuiResources(process.Handle, 0) + GetGuiResources(process.Handle, 1);
        for (int i = 0; i < 2000; i++)
        {
            using var icon = TrayIconRenderer.Create((i % 1000).ToString());
            _ = icon.Handle;
        }
        int after = GetGuiResources(process.Handle, 0) + GetGuiResources(process.Handle, 1);
        Assert.InRange(after - before, -10, 10);
    }
}

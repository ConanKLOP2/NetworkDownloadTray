using System.Buffers.Binary;
using System.Drawing;
using System.IO;

namespace NetworkDownloadTray.Services;

public static class TrayIconRenderer
{
    // ARGB. The yellow is unreadable on a light taskbar (about 1.3:1), so that one gets a dark amber (6.2:1).
    private const uint DarkTaskbarColor = 0xFFFFD237, LightTaskbarColor = 0xFF7A5200;

    // 5x7: digits, then dash and dot.
    private static readonly string[][] Wide =
    [
        ["11111","10001","10001","10001","10001","10001","11111"],
        ["00100","01100","00100","00100","00100","00100","01110"],
        ["11110","00001","00001","01110","10000","10000","11111"],
        ["11110","00001","00001","01110","00001","00001","11110"],
        ["10010","10010","10010","11111","00010","00010","00010"],
        ["11111","10000","10000","11110","00001","00001","11110"],
        ["01110","10000","10000","11110","10001","10001","01110"],
        ["11111","00001","00010","00100","01000","01000","01000"],
        ["01110","10001","10001","01110","10001","10001","01110"],
        ["01110","10001","10001","01111","00001","00001","01110"]
    ];
    private static readonly string[] Dash = ["00000","00000","00000","11111","00000","00000","00000"];
    private static readonly string[] Dot = ["00000","00000","00000","00000","00000","00100","00100"];

    // 4x7 digits.
    private static readonly string[][] Medium =
    [
        ["1111","1001","1001","1001","1001","1001","1111"],
        ["0010","0110","0010","0010","0010","0010","0111"],
        ["1110","0001","0001","0110","1000","1000","1111"],
        ["1110","0001","0001","0110","0001","0001","1110"],
        ["1001","1001","1001","1111","0001","0001","0001"],
        ["1111","1000","1000","1110","0001","0001","1110"],
        ["0110","1000","1000","1110","1001","1001","0110"],
        ["1111","0001","0001","0010","0100","0100","0100"],
        ["0110","1001","1001","0110","1001","1001","0110"],
        ["0110","1001","1001","0111","0001","0001","0110"]
    ];

    // 3x7 digits.
    private static readonly string[][] Compact =
    [
        ["111","101","101","101","101","101","111"],
        ["010","110","010","010","010","010","111"],
        ["110","001","001","010","100","100","111"],
        ["110","001","001","110","001","001","110"],
        ["101","101","101","111","001","001","001"],
        ["111","100","100","110","001","001","110"],
        ["011","100","100","111","101","101","111"],
        ["111","001","001","010","010","100","100"],
        ["111","101","101","111","101","101","111"],
        ["111","101","101","111","001","001","110"]
    ];

    // Text layout per base canvas, indexed by character count - 1: font width, pixel block, gap in canvas pixels.
    private readonly record struct Layout(int Width, int Sx, int Sy, int Gap);
    private static readonly Layout[] Base16 = [new(5,1,1,0), new(5,1,1,1), new(4,1,1,1), new(3,1,1,1)];
    private static readonly Layout[] Base20 = [new(5,2,2,0), new(4,2,2,2), new(5,1,2,2), new(4,1,2,1)];
    private static readonly Layout[] Base24 = [new(5,2,2,0), new(5,2,2,2), new(3,2,2,2), new(5,1,2,1)];

    public static string DisplayText(double speed, bool measuring, bool available = true) =>
        !available ? "-" : measuring ? "..." :
        DownloadSpeedCalculator.FormatMegabits(Math.Min(9999, speed));

    // Icon(Stream) copies the bytes into its own buffer, so the stream can be disposed.
    public static Icon Create(string text, int size = 16, bool lightTaskbar = false, uint? contrastColor = null)
    {
        using var stream = new MemoryStream(EncodeIco(text, size, lightTaskbar, contrastColor), writable: false);
        return new Icon(stream, size, size);
    }

    // Draws on a 16, 20 or 24 px canvas and enlarges it by a whole factor, so every stroke keeps one thickness.
    public static bool[,] RenderPixels(string text, int size = 16)
    {
        if (size < 16 || size > 64) throw new ArgumentOutOfRangeException(nameof(size));
        if (text is not ("..." or "-") && (string.IsNullOrEmpty(text) || text.Length > 4 || !text.All(char.IsAsciiDigit)))
            throw new ArgumentException("Use one to four digits, \"...\" or \"-\".", nameof(text));
        // Largest canvas multiple that fits; the smaller canvas wins a tie.
        int canvas = 16, factor = size / 16;
        if (20 * (size / 20) > canvas * factor) { canvas = 20; factor = size / 20; }
        if (24 * (size / 24) > canvas * factor) { canvas = 24; factor = size / 24; }
        int offset = (size - canvas * factor) / 2;
        int top = canvas == 20 ? 3 : 5;
        var pixels = new bool[size, size];

        void Fill(int x, int y, int width, int height)
        {
            for (int j = offset + y * factor; j < offset + (y + height) * factor; j++)
            for (int i = offset + x * factor; i < offset + (x + width) * factor; i++)
                pixels[j, i] = true;
        }

        if (text == "..." && canvas != 16)
        {
            for (int dot = 0; dot < 3; dot++) Fill(3 + dot * (canvas == 20 ? 6 : 8), top + 10, 2, 4);
            return pixels;
        }
        var layout = (canvas == 16 ? Base16 : canvas == 20 ? Base20 : Base24)[text.Length - 1];
        if (text == "...") layout = new(5, 1, 1, 0);
        int advance = layout.Width * layout.Sx + layout.Gap;
        int left = (canvas - (text.Length * advance - layout.Gap)) / 2;
        for (int c = 0; c < text.Length; c++)
        {
            string[] glyph = text[c] switch
            {
                '-' => Dash,
                '.' => Dot,
                char digit => (layout.Width == 5 ? Wide : layout.Width == 4 ? Medium : Compact)[digit - '0']
            };
            for (int y = 0; y < 7; y++)
            for (int x = 0; x < glyph[y].Length; x++)
                if (glyph[y][x] == '1')
                    Fill(left + c * advance + x * layout.Sx, top + y * layout.Sy, layout.Sx, layout.Sy);
        }
        return pixels;
    }

    // ICO DIB: explicit BGRA alpha AND a 1-bit transparency mask. No GetHicon
    // conversion, disk I/O, or shared URI cache involved.
    public static byte[] EncodeIco(string text, int size = 16, bool lightTaskbar = false, uint? contrastColor = null)
    {
        bool[,] pixels = RenderPixels(text, size);
        uint color = contrastColor ?? (lightTaskbar ? LightTaskbarColor : DarkTaskbarColor);
        int maskStride = ((size + 31) / 32) * 4;
        int imageBytes = size * size * 4 + maskStride * size;
        var ico = new byte[22 + 40 + imageBytes];
        Span<byte> s = ico;
        // ICONDIR + ICONDIRENTRY (reserved, width/height, colors, reserved stay zero).
        BinaryPrimitives.WriteUInt16LittleEndian(s[2..], 1);
        BinaryPrimitives.WriteUInt16LittleEndian(s[4..], 1);
        s[6] = (byte)size; s[7] = (byte)size;
        BinaryPrimitives.WriteUInt16LittleEndian(s[10..], 1);
        BinaryPrimitives.WriteUInt16LittleEndian(s[12..], 32);
        BinaryPrimitives.WriteInt32LittleEndian(s[14..], 40 + imageBytes);
        BinaryPrimitives.WriteInt32LittleEndian(s[18..], 22);
        // BITMAPINFOHEADER (compression, resolution, palette fields stay zero).
        BinaryPrimitives.WriteInt32LittleEndian(s[22..], 40);
        BinaryPrimitives.WriteInt32LittleEndian(s[26..], size);
        BinaryPrimitives.WriteInt32LittleEndian(s[30..], size * 2);
        BinaryPrimitives.WriteUInt16LittleEndian(s[34..], 1);
        BinaryPrimitives.WriteUInt16LittleEndian(s[36..], 32);
        BinaryPrimitives.WriteInt32LittleEndian(s[42..], imageBytes);
        int p = 62;
        for (int y = size - 1; y >= 0; y--)
        for (int x = 0; x < size; x++, p += 4)
            if (pixels[y, x]) BinaryPrimitives.WriteUInt32LittleEndian(s[p..], color);
        for (int y = size - 1; y >= 0; y--, p += maskStride)
        for (int x = 0; x < size; x++)
            if (!pixels[y, x]) ico[p + x / 8] |= (byte)(0x80 >> (x % 8));
        return ico;
    }
}

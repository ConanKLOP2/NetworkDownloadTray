using System.Buffers.Binary;
using System.Runtime.InteropServices;

// Every P/Invoke in this assembly targets a Windows DLL; never probe the app folder (iphlpapi is not a KnownDLL).
[assembly: DefaultDllImportSearchPaths(DllImportSearchPath.System32)]

namespace NetworkDownloadTray.Services.Native;

internal static class IpHelperApi
{
    // MIB_IF_TABLE2 / MIB_IF_ROW2 layout from netioapi.h; all fields are fixed-size, so x86 and x64 match.
    internal const int RowsOffset = 8, RowSize = 1352;
    internal const int GuidOffset = 12, AliasOffset = 28, DescriptionOffset = 542;
    internal const int TypeOffset = 1128, OperStatusOffset = 1156, InOctetsOffset = 1208;

    [DllImport("iphlpapi.dll")]
    internal static extern int GetIfTable2(out IntPtr table);
    [DllImport("iphlpapi.dll")]
    internal static extern void FreeMibTable(IntPtr memory);

    [DllImport("iphlpapi.dll")]
    internal static extern int GetIfEntry2(IntPtr row);

    // MIB_IF_ROW2: InterfaceLuid @0 (8 bytes), InterfaceIndex @8. GetIfEntry2 looks up by Luid when it is set.
    internal static long Luid(IntPtr row) => Marshal.ReadInt64(row, 0);
    internal static void SetLookupLuid(IntPtr row, long luid)
    {
        Marshal.WriteInt64(row, 0, luid);
        Marshal.WriteInt32(row, 8, 0);
    }

    internal static int RowCount(IntPtr table) => Marshal.ReadInt32(table);
    internal static IntPtr Row(IntPtr table, int index) => table + RowsOffset + index * RowSize;

    internal static Guid InterfaceGuid(IntPtr row)
    {
        // Two 64-bit reads instead of PtrToStructure<Guid>, which boxes on every call.
        Span<byte> bytes = stackalloc byte[16];
        BinaryPrimitives.WriteInt64LittleEndian(bytes, Marshal.ReadInt64(row, GuidOffset));
        BinaryPrimitives.WriteInt64LittleEndian(bytes[8..], Marshal.ReadInt64(row, GuidOffset + 8));
        return new Guid(bytes);
    }

    // Allocation-free mixed hash of the row's InterfaceGuid, for order-independent table signatures.
    internal static ulong GuidHash(IntPtr row)
    {
        ulong x = (ulong)Marshal.ReadInt64(row, GuidOffset) * 0x9E3779B97F4A7C15UL;
        ulong y = (ulong)Marshal.ReadInt64(row, GuidOffset + 8) * 0xC2B2AE3D27D4EB4FUL;
        ulong h = x ^ (y >> 29) ^ (y << 17);
        h ^= h >> 32;
        return h * 0xFF51AFD7ED558CCDUL;
    }

    internal static ulong TableSignature(IntPtr table)
    {
        int count = RowCount(table);
        ulong sum = 0, xor = 0;
        for (int i = 0; i < count; i++)
        {
            ulong h = GuidHash(Row(table, i));
            sum += h;
            xor ^= h;
        }
        return sum ^ (xor * 31) ^ (ulong)count;
    }

    internal static string Alias(IntPtr row) => Marshal.PtrToStringUni(row + AliasOffset) ?? "";
    internal static string Description(IntPtr row) => Marshal.PtrToStringUni(row + DescriptionOffset) ?? "";
    internal static uint Type(IntPtr row) => (uint)Marshal.ReadInt32(row, TypeOffset);
    internal static uint OperStatus(IntPtr row) => (uint)Marshal.ReadInt32(row, OperStatusOffset);
    internal static long InOctets(IntPtr row)
    {
        ulong value = (ulong)Marshal.ReadInt64(row, InOctetsOffset);
        return value > long.MaxValue ? long.MaxValue : (long)value;
    }
}

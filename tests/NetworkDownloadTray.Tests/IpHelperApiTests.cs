using System;
using System.Linq;
using System.Runtime.InteropServices;
using NetworkDownloadTray.Services.Native;

namespace NetworkDownloadTray.Tests;

// Hand-built MIB tables: values a real machine cannot be made to produce on demand.
public class IpHelperApiTests
{
    [Fact]
    public void InOctetsClampsCountersAboveTheSignedRange() => WithTable([Guid.NewGuid()], table =>
    {
        IntPtr row = IpHelperApi.Row(table, 0);
        foreach (var (raw, expected) in new[] { (0L, 0L), (123L, 123L), (long.MaxValue, long.MaxValue),
            (long.MinValue, long.MaxValue), (-1L, long.MaxValue) })
        {
            Marshal.WriteInt64(row, IpHelperApi.InOctetsOffset, raw);
            Assert.Equal(expected, IpHelperApi.InOctets(row));
        }
    });

    [Fact]
    public void TableSignatureIgnoresOrderButNotMembership()
    {
        Guid a = Guid.NewGuid(), b = Guid.NewGuid(), c = Guid.NewGuid();
        ulong ab = Signature(a, b);
        Assert.Equal(ab, Signature(b, a));
        // Same row count, one adapter swapped for another.
        Assert.NotEqual(ab, Signature(a, c));
        Assert.NotEqual(ab, Signature(a, b, c));
    }

    private static ulong Signature(params Guid[] guids)
    {
        ulong result = 0;
        WithTable(guids, table => result = IpHelperApi.TableSignature(table));
        return result;
    }

    private static void WithTable(Guid[] guids, Action<IntPtr> body)
    {
        int size = IpHelperApi.RowsOffset + guids.Length * IpHelperApi.RowSize;
        IntPtr table = Marshal.AllocHGlobal(size);
        try
        {
            Marshal.Copy(new byte[size], 0, table, size);
            Marshal.WriteInt32(table, guids.Length);
            foreach (var (guid, i) in guids.Select((g, i) => (g, i)))
                Marshal.Copy(guid.ToByteArray(), 0, IpHelperApi.Row(table, i) + IpHelperApi.GuidOffset, 16);
            body(table);
        }
        finally { Marshal.FreeHGlobal(table); }
    }
}

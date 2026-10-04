using System.Security.Cryptography;
using Xunit;

namespace DDXConv.Tests;

/// <summary>
///     The embedded engine tiling tables (<see cref="DdxXdrTilingTables" />) are the executable's bytes, parse to the
///     named globals' values, and pass the self-check that ties them to the untile's own addressing.
/// </summary>
public sealed class DdxXdrTilingTablesTests
{
    /// <summary>
    ///     The 244 bytes at 0x83257734 of the 2010-8-22 MemDebug XEX (file offset 0x1244D34 of
    ///     <c>Fallout_Release_MemDebug.exe</c>, section 7 raw offset 0x11FDA00 + 0x47334), as the measurement read them.
    /// </summary>
    [Fact]
    public void EmbeddedBytes_AreTheExecutablesTable()
    {
        Assert.Equal(244, DdxXdrTilingTables.Bytes.Length);
        Assert.Equal("f41b94c5625fb0741223c4a709274c46913a2d717328f4127d60b1d2698da239",
            Convert.ToHexStringLower(SHA256.HashData(DdxXdrTilingTables.Bytes)));
    }

    /// <summary>Every row's rectangles, pitch, advance and bits per pixel are the globals' values.</summary>
    [Fact]
    public void Rows_ParseToTheNamedGlobals()
    {
        DdxXdrTileRect[][] dxt1 =
        [
            [new(0, 0, 128, 8), new(128, 16, 128, 8)],
            [new(0, 0, 64, 8)],
            [new(0, 0, 64, 4)]
        ];
        DdxXdrTileRect[][] dxn =
        [
            [new(0, 0, 128, 8), new(0, 16, 128, 8), new(128, 32, 128, 8), new(128, 48, 128, 8)],
            [new(0, 0, 64, 8), new(0, 16, 64, 8)],
            [new(0, 0, 64, 8)]
        ];
        DdxXdrTileRect[][] dxt35 =
        [
            [
                new(0, 0, 128, 4), new(256, 0, 128, 4), new(0, 8, 128, 4), new(256, 8, 128, 4),
                new(128, 16, 128, 4), new(384, 16, 128, 4), new(128, 24, 128, 4), new(384, 24, 128, 4)
            ],
            [new(0, 0, 64, 4), new(256, 0, 64, 4), new(0, 8, 64, 4), new(256, 8, 64, 4)],
            [new(0, 0, 64, 4), new(256, 0, 64, 4)]
        ];
        DdxXdrTileRect[][][] rows = [dxt1, dxn, dxt35, dxt1];
        int[] pitch = [256, 256, 512, 256];
        int[] advance = [8192, 16384, 16384, 8192];
        int[] bitsPerPixel = [4, 8, 8, 4];

        for (var row = 1; row <= 4; row++)
        {
            Assert.Equal(pitch[row - 1], DdxXdrTilingTables.PitchOf(row));
            Assert.Equal(advance[row - 1], DdxXdrTilingTables.AdvanceOf(row));
            Assert.Equal(bitsPerPixel[row - 1], DdxXdrTilingTables.BitsPerPixelOf(row));
            for (var slot = 0; slot < DdxXdrTilingTables.SlotCount; slot++)
            {
                Assert.Equal(rows[row - 1][slot], DdxXdrTilingTables.RectsOf(row, slot).ToArray());
            }
        }

        Assert.Throws<ArgumentOutOfRangeException>(() => DdxXdrTilingTables.PitchOf(0));
        Assert.Throws<ArgumentOutOfRangeException>(() => DdxXdrTilingTables.SlotBytes(1, 3));
    }

    /// <summary>The measured per-row stream totals: 2,048/512/256 for DXT1, 4,096/1,024/512 for the 16-byte rows.</summary>
    [Theory]
    [InlineData(1, 2048, 512, 256)]
    [InlineData(2, 4096, 1024, 512)]
    [InlineData(3, 4096, 1024, 512)]
    [InlineData(4, 2048, 512, 256)]
    public void SlotBytes_AreTheMeasuredTotals(int row, int slot0, int slot1, int slot2)
    {
        Assert.Equal((slot0, slot1, slot2),
            (DdxXdrTilingTables.SlotBytes(row, 0), DdxXdrTilingTables.SlotBytes(row, 1),
                DdxXdrTilingTables.SlotBytes(row, 2)));
    }

    /// <summary>
    ///     The self-check holds: every rectangle fits its slot, slot 0 stores exactly a 16x16-block level, slot 1 an
    ///     8x8-block level and slot 2 the 23 tail level blocks plus the 9 padding blocks, at the tiled offsets the
    ///     untile reads. A table that failed it would keep every 3XDR on the mip-0-only route.
    /// </summary>
    [Fact]
    public void SelfCheck_Passes()
    {
        Assert.Null(DdxXdrTilingTables.SelfCheckFailure);
    }

    /// <summary>
    ///     <c>BSTexMemHeap::DDSToTMBType</c> on the low six bits: the four admitted formats, DXT3A (row 4, no file in
    ///     the corpus), and 0 for everything else, DXT5A (0x7B) and the 0x82 base format included.
    /// </summary>
    [Theory]
    [InlineData(0x52u, 1)]
    [InlineData(0x12u, 1)]
    [InlineData(0x71u, 2)]
    [InlineData(0x53u, 3)]
    [InlineData(0x54u, 3)]
    [InlineData(0x7Au, 4)]
    [InlineData(0x7Bu, 0)]
    [InlineData(0x82u, 0)]
    [InlineData(0x86u, 0)]
    [InlineData(0x06u, 0)]
    public void TmbType_IsTheEnginesMapping(uint formatByte, int expected)
    {
        Assert.Equal(expected, DdxXdrTilingTables.TmbType(formatByte));
    }

    /// <summary>The tail's unread blocks, the same for every row.</summary>
    [Fact]
    public void TailPaddingBlocks_AreTheNineUnreadBlocks()
    {
        (int X, int Y)[] expected = [(0, 0), (0, 3), (1, 1), (1, 2), (1, 3), (2, 2), (2, 3), (3, 2), (3, 3)];

        Assert.Equal(expected, DdxXdrTilingTables.TailPaddingBlocks.ToArray());
    }
}

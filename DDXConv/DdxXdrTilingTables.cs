using System.Buffers.Binary;

namespace DDXConv;

/// <summary>
///     The Xbox 360 engine's 3XDR tiling tables: the 244 bytes of <c>.data</c> that Fallout: New Vegas keeps at
///     0x83257734..0x83257827 in the MemDebug XEX of 2010-8-22 (the same bytes occur exactly once in every X360 build
///     of the game). The PDB names them <c>NiXenonSourceTextureData::pFirstTilingRectsA</c> (0x83257734,
///     <c>char[4][3]</c>), <c>pTextureTileRectsA</c> (0x83257740, <c>TextureTileRect[25]</c>),
///     <c>pTilingRectCountsA</c> (0x83257808, <c>char[4][3]</c>), <c>pTilingStridesA</c> (0x83257814, <c>u16[4]</c>),
///     <c>pTiledTextureLevelOffsetsA</c> (0x8325781C, <c>u16[4]</c>) and <c>pBitsPerPixel</c> (0x83257824,
///     <c>char[4]</c>). Rows are indexed by <c>BSTexMemHeap::DDSToTMBType</c> minus one; the three slots of a row are
///     the 64-texel level, the 32-texel level and the packed mip tail.
///     <para>
///         The loader (<c>NiXenonSourceTextureData::CreateFromDDXFile</c>, PDB [0004:0063AD78]) decompresses a 3XDR's
///         single stream and copies rectangle after rectangle out of it, slot by slot, into the texture's GPU memory,
///         with each slot one <see cref="AdvanceOf" /> further on. What it builds is the standard XG tiled surface of
///         each level with its unused bytes left out of the file: the rectangles cover exactly the 256 blocks of a
///         16x16-block level (slot 0), the 64 blocks of an 8x8-block level (slot 1), and the 32 blocks of the 8x4-block
///         rectangle that holds the packed tail (slot 2), of which 23 are the five tail levels and 9 are padding no
///         level reads (<see cref="TailPaddingBlocks" />). <see cref="SelfCheckFailure" /> verifies those facts against
///         the untile's own addressing before the table is trusted.
///     </para>
/// </summary>
internal static class DdxXdrTilingTables
{
    /// <summary>The virtual address of the table block in the MemDebug XEX (section 7, <c>.data</c>).</summary>
    internal const uint TableAddress = 0x83257734;

    /// <summary>The slots a row describes: the 64-texel level, the 32-texel level and the packed tail.</summary>
    internal const int SlotCount = 3;

    /// <summary>Every slot surface is one macro tile wide: 32 blocks, the pitch the tiled addressing uses.</summary>
    internal const int SlotPitchBlocks = 32;

    private const int RowCount = 4;
    private const int RectTotal = 25;
    private const int FirstRectOffset = 0;
    private const int RectsOffset = 12;
    private const int RectCountOffset = 212;
    private const int PitchOffset = 224;
    private const int AdvanceOffset = 232;
    private const int BitsPerPixelOffset = 240;
    private const int TableLength = 244;

    /// <summary>
    ///     The 244 table bytes, big-endian as the PowerPC stores them (SHA-256
    ///     f41b94c5625fb0741223c4a709274c46913a2d717328f4127d60b1d2698da239).
    /// </summary>
    private static readonly byte[] TableBytes =
    [
        // pFirstTilingRectsA[4][3] at 0x83257734: the first rectangle of each (row, slot)
        0x00, 0x02, 0x03, 0x12, 0x16, 0x18, 0x04, 0x0C, 0x10, 0x00, 0x02, 0x03,
        // pTextureTileRectsA[25] at 0x83257740: u16 cByteOffsetX, cLineOffsetY, cBytesWide, cLinesHigh
        0x00, 0x00, 0x00, 0x00, 0x00, 0x80, 0x00, 0x08, // 0: (0, 0, 128, 8)      DXT1 slot 0
        0x00, 0x80, 0x00, 0x10, 0x00, 0x80, 0x00, 0x08, // 1: (128, 16, 128, 8)
        0x00, 0x00, 0x00, 0x00, 0x00, 0x40, 0x00, 0x08, // 2: (0, 0, 64, 8)       DXT1 slot 1
        0x00, 0x00, 0x00, 0x00, 0x00, 0x40, 0x00, 0x04, // 3: (0, 0, 64, 4)       DXT1 slot 2
        0x00, 0x00, 0x00, 0x00, 0x00, 0x80, 0x00, 0x04, // 4: (0, 0, 128, 4)      DXT3/DXT5 slot 0
        0x01, 0x00, 0x00, 0x00, 0x00, 0x80, 0x00, 0x04, // 5: (256, 0, 128, 4)
        0x00, 0x00, 0x00, 0x08, 0x00, 0x80, 0x00, 0x04, // 6: (0, 8, 128, 4)
        0x01, 0x00, 0x00, 0x08, 0x00, 0x80, 0x00, 0x04, // 7: (256, 8, 128, 4)
        0x00, 0x80, 0x00, 0x10, 0x00, 0x80, 0x00, 0x04, // 8: (128, 16, 128, 4)
        0x01, 0x80, 0x00, 0x10, 0x00, 0x80, 0x00, 0x04, // 9: (384, 16, 128, 4)
        0x00, 0x80, 0x00, 0x18, 0x00, 0x80, 0x00, 0x04, // 10: (128, 24, 128, 4)
        0x01, 0x80, 0x00, 0x18, 0x00, 0x80, 0x00, 0x04, // 11: (384, 24, 128, 4)
        0x00, 0x00, 0x00, 0x00, 0x00, 0x40, 0x00, 0x04, // 12: (0, 0, 64, 4)      DXT3/DXT5 slot 1
        0x01, 0x00, 0x00, 0x00, 0x00, 0x40, 0x00, 0x04, // 13: (256, 0, 64, 4)
        0x00, 0x00, 0x00, 0x08, 0x00, 0x40, 0x00, 0x04, // 14: (0, 8, 64, 4)
        0x01, 0x00, 0x00, 0x08, 0x00, 0x40, 0x00, 0x04, // 15: (256, 8, 64, 4)
        0x00, 0x00, 0x00, 0x00, 0x00, 0x40, 0x00, 0x04, // 16: (0, 0, 64, 4)      DXT3/DXT5 slot 2
        0x01, 0x00, 0x00, 0x00, 0x00, 0x40, 0x00, 0x04, // 17: (256, 0, 64, 4)
        0x00, 0x00, 0x00, 0x00, 0x00, 0x80, 0x00, 0x08, // 18: (0, 0, 128, 8)     DXN slot 0
        0x00, 0x00, 0x00, 0x10, 0x00, 0x80, 0x00, 0x08, // 19: (0, 16, 128, 8)
        0x00, 0x80, 0x00, 0x20, 0x00, 0x80, 0x00, 0x08, // 20: (128, 32, 128, 8)
        0x00, 0x80, 0x00, 0x30, 0x00, 0x80, 0x00, 0x08, // 21: (128, 48, 128, 8)
        0x00, 0x00, 0x00, 0x00, 0x00, 0x40, 0x00, 0x08, // 22: (0, 0, 64, 8)      DXN slot 1
        0x00, 0x00, 0x00, 0x10, 0x00, 0x40, 0x00, 0x08, // 23: (0, 16, 64, 8)
        0x00, 0x00, 0x00, 0x00, 0x00, 0x40, 0x00, 0x08, // 24: (0, 0, 64, 8)      DXN slot 2
        // pTilingRectCountsA[4][3] at 0x83257808: rectangles per (row, slot)
        0x02, 0x01, 0x01, 0x04, 0x02, 0x01, 0x08, 0x04, 0x02, 0x02, 0x01, 0x01,
        // pTilingStridesA[4] at 0x83257814: the row pitch of a slot surface, in bytes
        0x01, 0x00, 0x01, 0x00, 0x02, 0x00, 0x01, 0x00,
        // pTiledTextureLevelOffsetsA[4] at 0x8325781C: the bytes one slot occupies
        0x20, 0x00, 0x40, 0x00, 0x40, 0x00, 0x20, 0x00,
        // pBitsPerPixel[4] at 0x83257824: used only by the loader's loop over levels wider than 64 texels
        0x04, 0x08, 0x08, 0x04
    ];

    private static readonly DdxXdrTileRect[] Rects = ParseRects();
    private static readonly ushort[] Pitches = ParseU16(PitchOffset, RowCount);
    private static readonly ushort[] Advances = ParseU16(AdvanceOffset, RowCount);

    /// <summary>
    ///     The 9 blocks of the packed tail the engine stores but no level reads, in 4x4-block coordinates of the
    ///     8x4-block tail rectangle. The five tail levels sit at <c>D3D::GetMipTailLevelOffsetCoords</c>: the 16x16 at
    ///     (4,0), the 8x8 at (2,0), the 4x4 at (1,0), the 2x2 at (0,2) and the 1x1 at (0,1); these are the rest. The
    ///     set is the same for every row, and the measurement found every one zero on 4,788 of 4,788 retail files.
    /// </summary>
    private static readonly (int X, int Y)[] TailPadding =
        [(0, 0), (0, 3), (1, 1), (1, 2), (1, 3), (2, 2), (2, 3), (3, 2), (3, 3)];

    private static readonly Lazy<string?> SelfCheck = new(RunSelfCheck);

    /// <summary>The embedded table bytes, for a caller that wants to pin them.</summary>
    internal static ReadOnlySpan<byte> Bytes => TableBytes;

    /// <summary>The 9 tail padding blocks, in tail block coordinates.</summary>
    internal static ReadOnlySpan<(int X, int Y)> TailPaddingBlocks => TailPadding;

    /// <summary>
    ///     Null when the table is consistent with the untile's addressing (see the class remarks), otherwise why not.
    ///     Evaluated once; <see cref="DdxXdrChainRebuilder" /> refuses the chain rebuild while it is non-null.
    /// </summary>
    internal static string? SelfCheckFailure => SelfCheck.Value;

    /// <summary>
    ///     <c>BSTexMemHeap::DDSToTMBType</c> on the low six bits of the format byte: 0x12 DXT1 to 1, 0x31 DXN to 2,
    ///     0x13 DXT3 and 0x14 DXT5 to 3, 0x3A DXT3A to 4, anything else to 0 (the loader indexes the tables at row -1
    ///     for a 0, so an unmapped format never takes the chain route).
    /// </summary>
    internal static int TmbType(uint formatByte)
    {
        return (formatByte & 0x3F) switch
        {
            0x12 => 1,
            0x31 => 2,
            0x13 or 0x14 => 3,
            0x3A => 4,
            _ => 0
        };
    }

    /// <summary>The rectangles of one slot of one row, in the order the loader copies them.</summary>
    internal static ReadOnlySpan<DdxXdrTileRect> RectsOf(int tmbType, int slot)
    {
        var index = CellIndex(tmbType, slot);
        return Rects.AsSpan(TableBytes[FirstRectOffset + index], TableBytes[RectCountOffset + index]);
    }

    /// <summary>The stream bytes one slot of one row consumes.</summary>
    internal static int SlotBytes(int tmbType, int slot)
    {
        var total = 0;
        foreach (var rect in RectsOf(tmbType, slot))
        {
            total += rect.Bytes;
        }

        return total;
    }

    /// <summary>The row pitch, in bytes, of a row's slot surfaces (256 for DXT1 and DXN, 512 for DXT3/DXT5).</summary>
    internal static int PitchOf(int tmbType)
    {
        return Pitches[RowIndex(tmbType)];
    }

    /// <summary>The bytes one slot occupies in the footprint (8,192 for DXT1, 16,384 for the 16-byte formats).</summary>
    internal static int AdvanceOf(int tmbType)
    {
        return Advances[RowIndex(tmbType)];
    }

    /// <summary>The bits per texel the loader's wide-level loop multiplies by (4 for DXT1, 8 for the others).</summary>
    internal static int BitsPerPixelOf(int tmbType)
    {
        return TableBytes[BitsPerPixelOffset + RowIndex(tmbType)];
    }

    private static int RowIndex(int tmbType)
    {
        if (tmbType is < 1 or > RowCount)
        {
            throw new ArgumentOutOfRangeException(nameof(tmbType), tmbType, "the table has rows 1 to 4");
        }

        return tmbType - 1;
    }

    private static int CellIndex(int tmbType, int slot)
    {
        if (slot is < 0 or >= SlotCount)
        {
            throw new ArgumentOutOfRangeException(nameof(slot), slot, "a row has slots 0 to 2");
        }

        return RowIndex(tmbType) * SlotCount + slot;
    }

    private static DdxXdrTileRect[] ParseRects()
    {
        if (TableBytes.Length != TableLength)
        {
            throw new InvalidOperationException($"the embedded table is {TableBytes.Length} bytes, not {TableLength}");
        }

        var rects = new DdxXdrTileRect[RectTotal];
        for (var i = 0; i < RectTotal; i++)
        {
            var at = RectsOffset + i * 8;
            rects[i] = new DdxXdrTileRect(
                BinaryPrimitives.ReadUInt16BigEndian(TableBytes.AsSpan(at)),
                BinaryPrimitives.ReadUInt16BigEndian(TableBytes.AsSpan(at + 2)),
                BinaryPrimitives.ReadUInt16BigEndian(TableBytes.AsSpan(at + 4)),
                BinaryPrimitives.ReadUInt16BigEndian(TableBytes.AsSpan(at + 6)));
        }

        return rects;
    }

    private static ushort[] ParseU16(int offset, int count)
    {
        var values = new ushort[count];
        for (var i = 0; i < count; i++)
        {
            values[i] = BinaryPrimitives.ReadUInt16BigEndian(TableBytes.AsSpan(offset + i * 2));
        }

        return values;
    }

    /// <summary>
    ///     The known per-row totals (the measured stream and footprint sizes of 5,092 retail files follow from them)
    ///     and the coverage facts the chain rebuild relies on: every rectangle stays inside its slot and under the
    ///     pitch (<c>memblt</c> copies nothing otherwise), slot 0 holds exactly a 16x16-block level, slot 1 exactly an
    ///     8x8-block level, and slot 2 exactly the 23 tail level blocks plus the 9 padding blocks, all at the tiled
    ///     offsets the untile reads.
    /// </summary>
    private static string? RunSelfCheck()
    {
        int[][] expectedSlotBytes = [[2048, 512, 256], [4096, 1024, 512], [4096, 1024, 512], [2048, 512, 256]];
        int[] expectedPitch = [256, 256, 512, 256];
        int[] expectedAdvance = [8192, 16384, 16384, 8192];
        int[] expectedBitsPerPixel = [4, 8, 8, 4];
        for (var row = 1; row <= RowCount; row++)
        {
            if (PitchOf(row) != expectedPitch[row - 1] || AdvanceOf(row) != expectedAdvance[row - 1] ||
                BitsPerPixelOf(row) != expectedBitsPerPixel[row - 1])
            {
                return $"row {row}: pitch {PitchOf(row)}, advance {AdvanceOf(row)}, bits per pixel " +
                       $"{BitsPerPixelOf(row)} are not the known {expectedPitch[row - 1]}, " +
                       $"{expectedAdvance[row - 1]}, {expectedBitsPerPixel[row - 1]}";
            }

            for (var slot = 0; slot < SlotCount; slot++)
            {
                if (SlotBytes(row, slot) != expectedSlotBytes[row - 1][slot])
                {
                    return $"row {row} slot {slot}: {SlotBytes(row, slot)} stream bytes, not the known " +
                           $"{expectedSlotBytes[row - 1][slot]}";
                }

                foreach (var rect in RectsOf(row, slot))
                {
                    if (rect.BytesWide <= 0 || rect.LinesHigh <= 0 || rect.BytesWide >= PitchOf(row) ||
                        rect.ByteOffsetX + rect.BytesWide > PitchOf(row) ||
                        (rect.LineOffsetY + rect.LinesHigh) * PitchOf(row) > AdvanceOf(row))
                    {
                        return $"row {row} slot {slot}: rectangle {rect} does not fit a slot of pitch " +
                               $"{PitchOf(row)} and {AdvanceOf(row)} bytes";
                    }
                }
            }
        }

        // Rows 1 to 3 are the rows a file can take; row 4 (DXT3A, no file in the corpus) repeats row 1's data.
        (int Row, uint Format)[] coverage = [(1, 0x52), (2, 0x71), (3, 0x54)];
        foreach (var (row, format) in coverage)
        {
            var failure = CheckCoverage(row, format);
            if (failure is not null)
            {
                return failure;
            }
        }

        return null;
    }

    private static string? CheckCoverage(int tmbType, uint format)
    {
        var blockSize = TextureUtilities.GetBlockSize(format);
        var pitch = PitchOf(tmbType);
        var advance = AdvanceOf(tmbType);
        for (var slot = 0; slot < SlotCount; slot++)
        {
            var covered = new bool[advance];
            foreach (var rect in RectsOf(tmbType, slot))
            {
                for (var line = 0; line < rect.LinesHigh; line++)
                {
                    Array.Fill(covered, true, (rect.LineOffsetY + line) * pitch + rect.ByteOffsetX, rect.BytesWide);
                }
            }

            var expected = ExpectedBlocks(slot);
            foreach (var (x, y) in expected)
            {
                var offset = TextureUtilities.TiledBlockByteOffset(x, y, SlotPitchBlocks, format);
                for (var b = 0; b < blockSize; b++)
                {
                    if (offset + b >= advance || !covered[offset + b])
                    {
                        return $"row {tmbType} slot {slot}: block ({x},{y}) at tiled offset {offset} is not stored";
                    }
                }
            }

            var coveredBytes = covered.Count(c => c);
            if (coveredBytes != expected.Count * blockSize)
            {
                return $"row {tmbType} slot {slot}: {coveredBytes} stored bytes for {expected.Count} blocks of " +
                       $"{blockSize} bytes";
            }
        }

        return null;
    }

    /// <summary>
    ///     The blocks a slot must store: slot 0 the 16x16 blocks of a 64-texel level, slot 1 the 8x8 of a 32-texel
    ///     level, slot 2 the five tail levels (16, 8, 4, 2 and 1 texels) at their tail offsets plus the padding.
    /// </summary>
    private static List<(int X, int Y)> ExpectedBlocks(int slot)
    {
        var blocks = new List<(int X, int Y)>();
        if (slot < 2)
        {
            var side = slot == 0 ? 16 : 8;
            for (var y = 0; y < side; y++)
            {
                for (var x = 0; x < side; x++)
                {
                    blocks.Add((x, y));
                }
            }

            return blocks;
        }

        int[] sides = [4, 2, 1, 1, 1];
        for (var level = 0; level < sides.Length; level++)
        {
            var (ox, oy) = TextureUtilities.ComputeTailLevelOffset(level, 16, 16);
            for (var y = 0; y < sides[level]; y++)
            {
                for (var x = 0; x < sides[level]; x++)
                {
                    blocks.Add((ox + x, oy + y));
                }
            }
        }

        blocks.AddRange(TailPadding);
        return blocks;
    }
}

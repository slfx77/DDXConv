using System.Buffers.Binary;
using DDXConv.Compression;

namespace DDXConv.Tests.Support;

/// <summary>
///     Builds engine-valid 3XDR files from KNOWN mip chains: the inverse of the engine's load. Every level is tiled
///     into its slot of the GPU footprint with <see cref="XgReferenceModel" /> (the decompile transcription, not
///     <c>TextureUtilities</c>), the footprint is gathered into the stream through this class's own copy of the
///     engine's rectangle table (the values at 0x83257734 in the MemDebug XEX, kept apart from
///     <c>DdxXdrTilingTables</c> so the two cannot share a transcription slip), and the header carries every field the
///     guards read, as the retail files do (the 2026-09-29 header census: 5,092 of 5,092). Each option breaks one
///     thing, so a control fails on exactly the property it names.
/// </summary>
internal static class SyntheticXdrChain
{
    private const int HeaderSize = 0x44;
    private const int SlotPitchBlocks = 32;

    // NiXenonSourceTextureData::pTextureTileRectsA rows 1..3 (DXT1, DXN, DXT3/DXT5), sliced per slot as
    // pFirstTilingRectsA / pTilingRectCountsA slice them: (byte x, row y, bytes wide, rows).
    private static readonly Rect[][] Dxt1Rows =
    [
        [new(0, 0, 128, 8), new(128, 16, 128, 8)],
        [new(0, 0, 64, 8)],
        [new(0, 0, 64, 4)]
    ];

    private static readonly Rect[][] DxnRows =
    [
        [new(0, 0, 128, 8), new(0, 16, 128, 8), new(128, 32, 128, 8), new(128, 48, 128, 8)],
        [new(0, 0, 64, 8), new(0, 16, 64, 8)],
        [new(0, 0, 64, 8)]
    ];

    private static readonly Rect[][] Dxt35Rows =
    [
        [
            new(0, 0, 128, 4), new(256, 0, 128, 4), new(0, 8, 128, 4), new(256, 8, 128, 4),
            new(128, 16, 128, 4), new(384, 16, 128, 4), new(128, 24, 128, 4), new(384, 24, 128, 4)
        ],
        [new(0, 0, 64, 4), new(256, 0, 64, 4), new(0, 8, 64, 4), new(256, 8, 64, 4)],
        [new(0, 0, 64, 4), new(256, 0, 64, 4)]
    ];

    /// <summary>One rectangle of the table.</summary>
    internal readonly record struct Rect(int X, int Y, int Wide, int Rows);

    /// <summary>What to break; the default builds a file every guard accepts.</summary>
    internal sealed class BuildOptions
    {
        /// <summary>
        ///     The version written big-endian at 6. DDXConv's own little-endian read at 7 sees the low byte (byte 8 is
        ///     zero), so a value such as 0x8004 passes DDXConv's version check as 4 and reaches the chain guards, which
        ///     read it signed as the engine does.
        /// </summary>
        public int Version { get; init; } = 4;

        /// <summary>Gather the stream through another row's rectangles: the wrong-table control.</summary>
        public int? GatherRow { get; init; }

        /// <summary>Reverse the order of the tail slot's 32 stored blocks in the stream.</summary>
        public bool ReverseTail { get; init; }

        /// <summary>Zero bytes appended to the stream before framing, so it decodes longer than the table's total.</summary>
        public int ExtraStreamBytes { get; init; }

        /// <summary>The last word on the header bytes.</summary>
        public Action<byte[]>? MutateHeader { get; init; }
    }

    /// <summary>The table row of a format: 1 DXT1, 2 DXN, 3 DXT3 and DXT5.</summary>
    internal static int RowOf(uint format)
    {
        return format switch
        {
            SyntheticDdx.Dxt1 => 1,
            SyntheticDdx.Ati2 => 2,
            SyntheticDdx.Dxt3 or SyntheticDdx.Dxt5 => 3,
            _ => throw new ArgumentOutOfRangeException(nameof(format), format, "no engine table row")
        };
    }

    /// <summary>Bytes per 4x4 block.</summary>
    internal static int BlockBytes(uint format)
    {
        return format is SyntheticDdx.Dxt1 or SyntheticDdx.Ati1 ? 8 : 16;
    }

    /// <summary>The FourCC DDXConv writes for the format.</summary>
    internal static string FourCcOf(uint format)
    {
        return format switch
        {
            SyntheticDdx.Dxt1 => "DXT1",
            SyntheticDdx.Dxt3 => "DXT3",
            SyntheticDdx.Dxt5 => "DXT5",
            SyntheticDdx.Ati2 => "ATI2",
            SyntheticDdx.Ati1 => "ATI1",
            _ => throw new ArgumentOutOfRangeException(nameof(format), format, "no FourCC")
        };
    }

    /// <summary>
    ///     Known mips in PC order: every block of level L carries the 16-bit words (L + 1) and (i + 1) repeated, so
    ///     no block is zero and no two blocks of the chain are equal.
    /// </summary>
    internal static byte[][] StampedMips(int size, int levels, int blockBytes)
    {
        var mips = new byte[levels][];
        for (var level = 0; level < levels; level++)
        {
            var side = Math.Max(1, (Math.Max(1, size >> level) + 3) / 4);
            var data = new byte[side * side * blockBytes];
            for (var i = 0; i < side * side; i++)
            {
                for (var b = 0; b < blockBytes; b += 4)
                {
                    data[i * blockBytes + b] = (byte)(level + 1);
                    data[i * blockBytes + b + 1] = (byte)(0x40 + level);
                    data[i * blockBytes + b + 2] = (byte)(i + 1);
                    data[i * blockBytes + b + 3] = (byte)((i + 1) >> 8);
                }
            }

            mips[level] = data;
        }

        return mips;
    }

    /// <summary>
    ///     A complete 3XDR of <paramref name="size" /> x <paramref name="size" /> texels declaring
    ///     <paramref name="levels" /> levels (1, or the full chain), whose stream is the known
    ///     <paramref name="mips" /> tiled and gathered the engine's way.
    /// </summary>
    internal static byte[] Build(uint format, int size, int levels, out byte[][] mips, BuildOptions? options = null)
    {
        options ??= new BuildOptions();
        var row = RowOf(format);
        var blockBytes = BlockBytes(format);
        mips = StampedMips(size, levels, blockBytes);
        var footprint = Footprint(mips, size, levels, blockBytes, AdvanceOf(row));
        var stream = Gather(footprint, options.GatherRow ?? row, size, levels);
        if (options.ReverseTail)
        {
            ReverseTailBlocks(stream, row, levels, blockBytes);
        }

        if (options.ExtraStreamBytes > 0)
        {
            Array.Resize(ref stream, stream.Length + options.ExtraStreamBytes);
        }

        using var payload = new MemoryStream();
        SyntheticDdx.WriteLzxStream(payload, stream);
        var header = Header(format, size, levels, footprint.Length, (int)payload.Length, options.Version,
            AdvanceOf(row));
        options.MutateHeader?.Invoke(header);
        return [.. header, .. payload.ToArray()];
    }

    /// <summary>Decompresses a DDX's single XMemCompress stream with the shipped decoder.</summary>
    internal static byte[] DecodeStream(byte[] file)
    {
        using var decompressor = new LzxDecompressor();
        var input = file[HeaderSize..];
        var inputCount = input.Length;
        var output = new byte[1 << 16];
        var outputCount = output.Length;
        var result = decompressor.Decompress(input, 0, ref inputCount, output, 0, ref outputCount);
        if (result != 0)
        {
            throw new InvalidDataException($"the stream did not decompress ({result})");
        }

        return output[..outputCount];
    }

    /// <summary>The fields of a DDS DDXConv wrote: width, height, mip count, FourCC and the payload after the 128-byte header.</summary>
    internal static (int Width, int Height, int Mips, string FourCc, byte[] Payload) ReadDds(byte[] dds)
    {
        return (BinaryPrimitives.ReadInt32LittleEndian(dds.AsSpan(16)),
            BinaryPrimitives.ReadInt32LittleEndian(dds.AsSpan(12)),
            BinaryPrimitives.ReadInt32LittleEndian(dds.AsSpan(28)),
            System.Text.Encoding.ASCII.GetString(dds, 84, 4),
            dds[128..]);
    }

    private static Rect[][] RowRects(int row)
    {
        return row switch
        {
            1 => Dxt1Rows,
            2 => DxnRows,
            3 => Dxt35Rows,
            _ => throw new ArgumentOutOfRangeException(nameof(row), row, "rows 1 to 3")
        };
    }

    private static int PitchOf(int row)
    {
        return row == 3 ? 512 : 256;
    }

    private static int AdvanceOf(int row)
    {
        return row == 1 ? 8192 : 16384;
    }

    /// <summary>
    ///     The GPU footprint the engine builds: the k-th slot it scatters sits at k x advance. Mip 0 goes in the first
    ///     (its 16x16 or 8x8 blocks XG-tiled at a 32-block pitch), the 32-texel level of a 64 in the second, and the
    ///     tail levels in the last, each at its <c>D3D::GetMipTailLevelOffsetCoords</c> origin inside a 16x16-texel
    ///     tail. Every block is stored in the GPU's 8in16 byte order, which the untile swaps back.
    /// </summary>
    private static byte[] Footprint(byte[][] mips, int size, int levels, int blockBytes, int advance)
    {
        var slots = levels < 2 ? 1 : size == 64 ? 3 : 2;
        var footprint = new byte[slots * advance];
        var tailBase = size == 64 ? 2 : 1;
        for (var level = 0; level < levels; level++)
        {
            int slotOffset, ox = 0, oy = 0;
            if (level < tailBase)
            {
                slotOffset = level * advance;
            }
            else
            {
                slotOffset = (slots - 1) * advance;
                (ox, oy) = XgReferenceModel.TailLevelOffsetBlocks(level - tailBase, 16, 16);
            }

            var side = Math.Max(1, (Math.Max(1, size >> level) + 3) / 4);
            for (var by = 0; by < side; by++)
            {
                for (var bx = 0; bx < side; bx++)
                {
                    var element = XgReferenceModel.TiledOffset(ox + bx, oy + by, SlotPitchBlocks, blockBytes);
                    var destination = slotOffset + element * blockBytes;
                    var source = (by * side + bx) * blockBytes;
                    for (var b = 0; b < blockBytes; b += 2)
                    {
                        footprint[destination + b] = mips[level][source + b + 1];
                        footprint[destination + b + 1] = mips[level][source + b];
                    }
                }
            }
        }

        return footprint;
    }

    /// <summary>The inverse of <c>memblt</c>: the slots' rectangles, in table order, row by row, out of the footprint.</summary>
    private static byte[] Gather(byte[] footprint, int row, int size, int levels)
    {
        var rects = RowRects(row);
        var pitch = PitchOf(row);
        var advance = AdvanceOf(row);
        var start = size == 32 ? 1 : 0;
        var end = levels < 2 ? start + 1 : 3;
        using var stream = new MemoryStream();
        var slotOffset = 0;
        for (var slot = start; slot < end; slot++)
        {
            foreach (var rect in rects[slot])
            {
                for (var line = 0; line < rect.Rows; line++)
                {
                    stream.Write(footprint, slotOffset + (rect.Y + line) * pitch + rect.X, rect.Wide);
                }
            }

            slotOffset += advance;
        }

        return stream.ToArray();
    }

    /// <summary>Reverses the tail slot's 32 stored blocks, which sit last in the stream.</summary>
    private static void ReverseTailBlocks(byte[] stream, int row, int levels, int blockBytes)
    {
        if (levels < 2)
        {
            throw new InvalidOperationException("a single-level file has no tail to reverse");
        }

        var tailBytes = RowRects(row)[2].Sum(rect => rect.Wide * rect.Rows);
        var blocks = tailBytes / blockBytes;
        var tail = stream.Length - tailBytes;
        Span<byte> swap = stackalloc byte[16];
        var temp = swap[..blockBytes];
        for (var i = 0; i < blocks / 2; i++)
        {
            var low = stream.AsSpan(tail + i * blockBytes, blockBytes);
            var high = stream.AsSpan(tail + (blocks - 1 - i) * blockBytes, blockBytes);
            low.CopyTo(temp);
            high.CopyTo(low);
            temp.CopyTo(high);
        }
    }

    /// <summary>
    ///     The 0x44-byte header with every field the guards read, as the retail files carry them: the version at 6,
    ///     the D3D Common dword, fetch dword 0 tiled with a 32-block pitch, dword 1 the format with the 8in16 endian
    ///     field and BaseAddress 0, dword 2 the size, dword 4 mip-max, dword 5 2D + packed mips + MipAddress one slot
    ///     on when there is a chain, then the footprint size at 0x3C and the chunk-1 (whole payload) size at 0x40.
    /// </summary>
    private static byte[] Header(uint format, int size, int levels, int footprintBytes, int payloadBytes,
        int version, int advance)
    {
        var header = new byte[HeaderSize];
        header[0] = (byte)'3';
        header[1] = (byte)'X';
        header[2] = (byte)'D';
        header[3] = (byte)'R';
        header[6] = (byte)(version >> 8);
        header[7] = (byte)version;
        WriteBigEndian(header, 0x08, 3);
        WriteBigEndian(header, 0x24, 0x81000002);
        WriteBigEndian(header, 0x28, format);
        WriteBigEndian(header, 0x2C, (uint)((size - 1) | ((size - 1) << 13)));
        WriteBigEndian(header, 0x34, (uint)((levels - 1) << 6));
        var mipAddress = levels > 1 ? (uint)(advance >> 12) << 12 : 0u;
        WriteBigEndian(header, 0x38, (1u << 9) | (1u << 11) | mipAddress);
        WriteBigEndian(header, 0x3C, (uint)footprintBytes);
        WriteBigEndian(header, 0x40, (uint)payloadBytes);
        return header;
    }

    /// <summary>Writes a big-endian u32 into the header.</summary>
    internal static void WriteBigEndian(byte[] buffer, int offset, uint value)
    {
        BinaryPrimitives.WriteUInt32BigEndian(buffer.AsSpan(offset), value);
    }
}

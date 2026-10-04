using System.Buffers.Binary;

namespace DDXConv;

/// <summary>
///     The engine's 3XDR load, replayed: the guards under which a file is exactly what
///     <c>NiXenonSourceTextureData::CreateFromDDXFile</c> loads (read big-endian, as the engine reads every header field
///     with a component size of 1 on its big-endian CPU), the <c>memblt</c> scatter of the decompressed stream into a
///     zeroed GPU footprint through <see cref="DdxXdrTilingTables" />, and the tail padding blocks no level reads.
///     <para>
///         The footprint is the single allocation the engine hands the GPU, byte for byte, which is also what a 3XDO of
///         the same texture stores: mip 0 tiled at offset 0 (BaseAddress 0), the chain at MipAddress one slot advance
///         on, the 32-texel level of a 64 in its own 32x32-block surface, and the packed tail last. The existing
///         single-chunk 3XDO decode (<see cref="DdxChunkProcessor.ProcessAlignedSurfaceChain" />) untiles exactly that
///         layout, so the guarded route is a scatter followed by the decode the 3XDO path already runs.
///     </para>
///     <para>
///         The guards, every one of which must hold (otherwise the conversion keeps its mip-0-only behavior):
///         G1 the magic is <c>3XDR</c>; G2 the version (the 16-bit value at 6, read signed as the engine reads it into
///         a short) is at least 4: below 4 the engine never decompresses the file, and a version with bit 15 set is
///         negative to the engine, which then reads no header at all, so 0x8000 to 0xFFFF are refused too; G3 the
///         format byte at 0x2B is 0x52, 0x53, 0x54 or 0x71 (DXT1, DXT3, DXT5, DXN with the 8in16
///         endian field the untile's 16-bit swap implements); G4 the texture is square and 32 or 64 texels wide (the
///         loader keys the slots on the width alone and squares it); G5 it declares one level or the full chain (the
///         loader scatters every slot whatever the count); G6 the fetch constant says tiled, 2D, packed mips and no
///         border; G7 BaseAddress is 0 and, with a chain, MipAddress is one slot advance, where the GPU reads the chain;
///         G8 the size at 0x3C is the slots' footprint; G9 the chunk-1 size at 0x40 is the whole payload, so there is no
///         chunk 2 (a stored 0 means "the rest of the file" and is refused too); G10 the single XMemCompress stream
///         consumed the whole payload and decoded to the table's stream total. G6 and G7 refuse no retail file; they
///         name what makes the GPU read the rebuilt footprint as the layout the untile assumes. All ten held on 5,092 of
///         5,092 retail 3XDR files.
///     </para>
/// </summary>
internal static class DdxXdrChainRebuilder
{
    /// <summary>The DDX header length; the compressed payload starts here.</summary>
    internal const int HeaderSize = 0x44;

    /// <summary>
    ///     Evaluates G1 to G9 on the header and the payload length and settles the plan.
    /// </summary>
    /// <param name="header">The file's first 0x44 bytes.</param>
    /// <param name="payloadLength">The bytes after the header.</param>
    /// <param name="plan">The plan when every header guard holds.</param>
    /// <param name="refusal">The first failing guard, as "G<i>n</i>: reason", or null.</param>
    internal static bool TryPlan(ReadOnlySpan<byte> header, int payloadLength, out DdxXdrChainPlan plan,
        out string? refusal)
    {
        plan = default;
        if (header.Length < HeaderSize)
        {
            refusal = $"the header is {header.Length} bytes, shorter than 0x44";
            return false;
        }

        if (!header[..4].SequenceEqual("3XDR"u8))
        {
            refusal = "G1: the magic is not 3XDR";
            return false;
        }

        if (DdxXdrTilingTables.SelfCheckFailure is { } tables)
        {
            refusal = "the embedded tiling tables failed their self-check: " + tables;
            return false;
        }

        // The engine reads these two bytes into a signed short (sStack_376 in CreateFromDDXFile) and gates the header
        // read on "2 <" and the decompression on "3 <", so a version with bit 15 set is negative there and the file is
        // never loaded. Read it signed too, so 0x8000 to 0xFFFF fail this guard with the other versions below 4.
        var version = BinaryPrimitives.ReadInt16BigEndian(header[6..]);
        if (version < 4)
        {
            refusal = $"G2: version {version} (bytes 6 and 7 read signed, as the engine reads them) is below 4, " +
                      "which the engine never decompresses";
            return false;
        }

        var d0 = BinaryPrimitives.ReadUInt32BigEndian(header[0x24..]);
        var d1 = BinaryPrimitives.ReadUInt32BigEndian(header[0x28..]);
        var d2 = BinaryPrimitives.ReadUInt32BigEndian(header[0x2C..]);
        var d3 = BinaryPrimitives.ReadUInt32BigEndian(header[0x30..]);
        var d4 = BinaryPrimitives.ReadUInt32BigEndian(header[0x34..]);
        var d5 = BinaryPrimitives.ReadUInt32BigEndian(header[0x38..]);

        uint formatByte = header[0x2B];
        if (formatByte is not (0x52 or 0x53 or 0x54 or 0x71))
        {
            refusal = $"G3: format byte 0x{formatByte:X2} is not DXT1, DXT3, DXT5 or DXN with the 8in16 endian field";
            return false;
        }

        var tmbType = DdxXdrTilingTables.TmbType(formatByte);
        var width = (int)(d2 & 0x1FFF) + 1;
        var height = (int)((d2 >> 13) & 0x1FFF) + 1;
        if (width != height || width is not (32 or 64))
        {
            refusal = $"G4: {width}x{height} is not a 32 or 64 texel square";
            return false;
        }

        var levels = (int)((d4 >> 6) & 0xF) + 1;
        var fullChain = width == 64 ? 7 : 6;
        if (levels != 1 && levels != fullChain)
        {
            refusal = $"G5: {levels} declared level(s) is neither 1 nor the full chain of {fullChain}";
            return false;
        }

        if ((d0 & 0x80000000u) == 0)
        {
            refusal = "G6: the fetch constant is not tiled";
            return false;
        }

        if (((d5 >> 9) & 0x3) != 1)
        {
            refusal = $"G6: the fetch constant's dimension is {(d5 >> 9) & 0x3}, not 2D";
            return false;
        }

        if (((d5 >> 11) & 0x1) == 0)
        {
            refusal = "G6: the fetch constant has no packed mips";
            return false;
        }

        if ((d3 & 0x80000000u) != 0)
        {
            refusal = "G6: the fetch constant has a border";
            return false;
        }

        if (d1 >> 12 != 0)
        {
            refusal = $"G7: BaseAddress is {d1 >> 12}, not 0";
            return false;
        }

        var advance = DdxXdrTilingTables.AdvanceOf(tmbType);
        var mipAddress = d5 >> 12;
        if (levels > 1 && mipAddress != (uint)(advance >> 12))
        {
            refusal = $"G7: MipAddress is {mipAddress}, not the slot advance {advance >> 12}";
            return false;
        }

        var startSlot = width == 32 ? 1 : 0;
        var endSlot = levels < 2 ? startSlot + 1 : DdxXdrTilingTables.SlotCount;
        var footprint = (endSlot - startSlot) * advance;
        var total = BinaryPrimitives.ReadUInt32BigEndian(header[0x3C..]);
        if (total != (uint)footprint)
        {
            refusal = $"G8: the size at 0x3C is {total}, the scattered slots make {footprint}";
            return false;
        }

        var chunk = BinaryPrimitives.ReadUInt32BigEndian(header[0x40..]);
        if (chunk == 0 || chunk != (uint)payloadLength)
        {
            refusal = $"G9: the chunk-1 size at 0x40 is {chunk}, the payload is {payloadLength} bytes";
            return false;
        }

        var stream = 0;
        for (var slot = startSlot; slot < endSlot; slot++)
        {
            stream += DdxXdrTilingTables.SlotBytes(tmbType, slot);
        }

        plan = new DdxXdrChainPlan(tmbType, formatByte, width, levels, startSlot, endSlot,
            DdxXdrTilingTables.PitchOf(tmbType), advance, TextureUtilities.GetBlockSize(formatByte), footprint, stream,
            (int)chunk);
        refusal = null;
        return true;
    }

    /// <summary>Evaluates G10 on the decompression result.</summary>
    /// <param name="plan">The plan from <see cref="TryPlan" />.</param>
    /// <param name="decodedLength">The decompressed stream's length.</param>
    /// <param name="compressedConsumed">The compressed bytes the single stream consumed.</param>
    /// <param name="refusal">The failing guard, or null.</param>
    internal static bool AcceptsStream(in DdxXdrChainPlan plan, int decodedLength, int compressedConsumed,
        out string? refusal)
    {
        if (compressedConsumed != plan.ChunkBytes)
        {
            refusal = $"G10: the stream consumed {compressedConsumed} of the {plan.ChunkBytes} payload bytes";
            return false;
        }

        if (decodedLength != plan.StreamBytes)
        {
            refusal = $"G10: the stream decoded to {decodedLength} bytes, the table's slots hold {plan.StreamBytes}";
            return false;
        }

        refusal = null;
        return true;
    }

    /// <summary>
    ///     <c>memblt</c>, exactly: scatters the stream into a zeroed footprint of the 0x3C size. For each slot from the
    ///     start slot, each of its rectangles in table order is <c>LinesHigh</c> rows of <c>BytesWide</c> bytes, read in
    ///     sequence from the stream and written at byte column <c>ByteOffsetX</c> and row <c>LineOffsetY</c> of the slot
    ///     viewed as rows of the pitch; after each slot the destination advances one slot. The stream is consumed to
    ///     its last byte (<see cref="AcceptsStream" /> made its length the table's total).
    /// </summary>
    internal static byte[] Scatter(ReadOnlySpan<byte> stream, in DdxXdrChainPlan plan)
    {
        if (stream.Length != plan.StreamBytes)
        {
            throw new ArgumentException($"the stream is {stream.Length} bytes, the plan scatters {plan.StreamBytes}",
                nameof(stream));
        }

        var footprint = new byte[plan.FootprintBytes];
        var cursor = 0;
        var slotOffset = 0;
        for (var slot = plan.StartSlot; slot < plan.EndSlot; slot++)
        {
            foreach (var rect in DdxXdrTilingTables.RectsOf(plan.TmbType, slot))
            {
                if (rect.BytesWide >= plan.Pitch)
                {
                    // memblt's own guard: a rectangle wider than the pitch copies nothing. No table row has one
                    // (the self-check refuses it), so this never runs on the embedded table.
                    continue;
                }

                var destination = slotOffset + rect.LineOffsetY * plan.Pitch + rect.ByteOffsetX;
                for (var line = 0; line < rect.LinesHigh; line++)
                {
                    stream.Slice(cursor, rect.BytesWide).CopyTo(footprint.AsSpan(destination, rect.BytesWide));
                    cursor += rect.BytesWide;
                    destination += plan.Pitch;
                }
            }

            slotOffset += plan.Advance;
        }

        return footprint;
    }

    /// <summary>
    ///     Counts the tail padding blocks that hold data and records each into the diagnostics. Every stream byte of a
    ///     guarded file has a place in the footprint, so nothing is "trailing"; the only stored bytes no level reads are
    ///     these 9 blocks (72 bytes for DXT1, 144 for the others). A zero block is the layout's padding, like a 3XDO's
    ///     tile padding, and counts nothing; one holding data is stored data the output does not carry.
    /// </summary>
    /// <returns>The padding blocks that hold data: 0 on every retail file measured.</returns>
    internal static int RecordTailPadding(ReadOnlySpan<byte> footprint, in DdxXdrChainPlan plan,
        DecodeDiagnostics? diagnostics)
    {
        if (!plan.HasTail)
        {
            return 0;
        }

        var withData = 0;
        foreach (var (x, y) in DdxXdrTilingTables.TailPaddingBlocks)
        {
            var offset = plan.TailOffset +
                         (int)TextureUtilities.TiledBlockByteOffset(x, y, DdxXdrTilingTables.SlotPitchBlocks,
                             plan.FormatByte);
            var block = footprint.Slice(offset, plan.BlockSize);
            if (block.ContainsAnyExcept((byte)0))
            {
                withData++;
                diagnostics?.RecordDroppedPaddingBlock(block);
            }
        }

        return withData;
    }
}

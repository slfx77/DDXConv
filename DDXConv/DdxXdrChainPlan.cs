namespace DDXConv;

/// <summary>
///     What the engine guards settled for one 3XDR file (<see cref="DdxXdrChainRebuilder.TryPlan" />): the tiling
///     table row, the slots the loader scatters, and the byte totals the stream and the rebuilt footprint must have.
/// </summary>
/// <param name="TmbType">The table row, as <c>BSTexMemHeap::DDSToTMBType</c> numbers it (1 DXT1, 2 DXN, 3 DXT3/DXT5).</param>
/// <param name="FormatByte">The format byte at 0x2B (DDXConv's ActualFormat).</param>
/// <param name="Width">The level-0 width, which is also the height (32 or 64).</param>
/// <param name="Levels">The declared level count: 1, or the full chain.</param>
/// <param name="StartSlot">The first slot scattered: 0 for a 64-texel texture, 1 for a 32-texel one.</param>
/// <param name="EndSlot">One past the last slot scattered: the start slot plus one for a single level, else 3.</param>
/// <param name="Pitch">The row pitch, in bytes, of the slot surfaces (<c>pTilingStridesA</c>).</param>
/// <param name="Advance">The bytes one slot occupies in the footprint (<c>pTiledTextureLevelOffsetsA</c>).</param>
/// <param name="BlockSize">The bytes per 4x4 block of the format.</param>
/// <param name="FootprintBytes">The rebuilt footprint's size, which the header states at 0x3C.</param>
/// <param name="StreamBytes">The decompressed stream's size: the rectangles of the scattered slots, in bytes.</param>
/// <param name="ChunkBytes">The chunk-1 size at 0x40, which is the whole compressed payload.</param>
internal readonly record struct DdxXdrChainPlan(
    int TmbType,
    uint FormatByte,
    int Width,
    int Levels,
    int StartSlot,
    int EndSlot,
    int Pitch,
    int Advance,
    int BlockSize,
    int FootprintBytes,
    int StreamBytes,
    int ChunkBytes)
{
    /// <summary>True when the file declares its full chain, so the last slot scattered is the packed mip tail.</summary>
    internal bool HasTail => Levels > 1;

    /// <summary>
    ///     The footprint offset of the packed tail, the last slot scattered (2 x <see cref="Advance" /> for a 64,
    ///     1 x <see cref="Advance" /> for a 32). Meaningful only with <see cref="HasTail" />.
    /// </summary>
    internal int TailOffset => (EndSlot - StartSlot - 1) * Advance;
}

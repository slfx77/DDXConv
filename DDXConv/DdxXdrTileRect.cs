namespace DDXConv;

/// <summary>
///     One rectangle of the engine's 3XDR tiling table (<c>NiXenonSourceTextureData::TextureTileRect</c>, PDB type
///     0x1AD3E, four big-endian u16 fields): <paramref name="LinesHigh" /> rows of <paramref name="BytesWide" /> bytes
///     at byte column <paramref name="ByteOffsetX" /> and row <paramref name="LineOffsetY" /> of a slot surface viewed
///     as rows of the table's pitch. The loader's <c>memblt</c> copies the rectangle row by row out of the decompressed
///     stream, which it reads strictly in order.
/// </summary>
internal readonly record struct DdxXdrTileRect(int ByteOffsetX, int LineOffsetY, int BytesWide, int LinesHigh)
{
    /// <summary>The stream bytes the rectangle consumes.</summary>
    internal int Bytes => BytesWide * LinesHigh;
}

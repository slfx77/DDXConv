using DDXConv.Tests.Support;
using Xunit;

namespace DDXConv.Tests;

/// <summary>
///     The guarded 3XDR route (<see cref="DdxXdrChainRebuilder" />) decodes every declared level of an engine-valid
///     file exactly, shown on synthetic chains built from KNOWN mips with the independent XG transcription and the
///     test's own copy of the engine's rectangle table (<see cref="SyntheticXdrChain" />). Controls: the other
///     16-byte table tiles by construction but breaks mip 0; a reversed tail puts data in the nine padding blocks; a
///     failed guard (version, shape, chain length, fetch-constant fields, sizes, stream total) keeps the mip-0-only
///     route with its earlier output and counters.
/// </summary>
public sealed class DdxXdrChainRebuildTests
{
    public static TheoryData<uint, int, int> Shapes => new()
    {
        { SyntheticDdx.Dxt1, 64, 7 },
        { SyntheticDdx.Dxt1, 32, 6 },
        { SyntheticDdx.Dxt1, 64, 1 },
        { SyntheticDdx.Dxt1, 32, 1 },
        { SyntheticDdx.Dxt3, 64, 7 },
        { SyntheticDdx.Dxt3, 32, 6 },
        { SyntheticDdx.Dxt5, 64, 7 },
        { SyntheticDdx.Dxt5, 32, 6 },
        { SyntheticDdx.Dxt5, 64, 1 },
        { SyntheticDdx.Ati2, 64, 7 },
        { SyntheticDdx.Ati2, 32, 6 },
        { SyntheticDdx.Ati2, 32, 1 }
    };

    /// <summary>
    ///     Every format class and shape the corpus has (DXT1; the DXT3/DXT5 shared row; DXN; 64 and 32 texels; a
    ///     single level and the full chain) round-trips: the DDS declares exactly the declared levels, its payload is
    ///     the known mips back to back, the counters are clean and the route is recorded.
    /// </summary>
    [Theory]
    [MemberData(nameof(Shapes))]
    public void EngineChain_RoundTripsEveryDeclaredLevel(uint format, int size, int levels)
    {
        var file = SyntheticXdrChain.Build(format, size, levels, out var mips);
        var diagnostics = new DecodeDiagnostics();

        var dds = new DdxParser().ConvertDdxToDds(file, new ConversionOptions { Diagnostics = diagnostics });
        var (width, height, mipCount, fourCc, payload) = SyntheticXdrChain.ReadDds(dds);

        Assert.Equal((size, size, levels), (width, height, mipCount));
        Assert.Equal(SyntheticXdrChain.FourCcOf(format), fourCc);
        Assert.Equal(mips.SelectMany(mip => mip).ToArray(), payload);
        Assert.Equal(DdxXdrRoute.EngineChain, diagnostics.ThreeXdrRoute);
        Assert.Null(diagnostics.ThreeXdrRefusal);
        Assert.True(diagnostics.IsLossless);
        Assert.Equal((0, 0L, 0L, 0, 0, 0),
            (diagnostics.TruncatedReads, diagnostics.PaddedBytes, diagnostics.DroppedTrailingBytes,
                diagnostics.DroppedTrailingDataBlocks, diagnostics.FullAtlasFallbacks,
                diagnostics.FilledMipTailBlocks));
    }

    /// <summary>
    ///     The two 16-byte rows store the same byte count per slot, so a DXT5 stream gathered through the DXN row (and
    ///     a DXN stream through the DXT3/DXT5 row) passes every size guard and tiles by construction, yet its mip 0
    ///     is not the texture's: the row's rectangle order is what the chain route gets right. Control: the same
    ///     file through its own row round-trips mip 0.
    /// </summary>
    [Theory]
    [InlineData(SyntheticDdx.Dxt5, 2)]
    [InlineData(SyntheticDdx.Ati2, 3)]
    public void WrongSixteenByteTable_TilesByConstructionButBreaksMipZero(uint format, int gatherRow)
    {
        var wrong = SyntheticXdrChain.Build(format, 64, 7, out var mips,
            new SyntheticXdrChain.BuildOptions { GatherRow = gatherRow });
        var right = SyntheticXdrChain.Build(format, 64, 7, out _);
        var wrongDiagnostics = new DecodeDiagnostics();

        var wrongPayload = SyntheticXdrChain.ReadDds(new DdxParser()
            .ConvertDdxToDds(wrong, new ConversionOptions { Diagnostics = wrongDiagnostics })).Payload;
        var rightPayload = SyntheticXdrChain.ReadDds(new DdxParser().ConvertDdxToDds(right)).Payload;

        Assert.Equal(DdxXdrRoute.EngineChain, wrongDiagnostics.ThreeXdrRoute);
        Assert.NotEqual(mips[0], wrongPayload[..mips[0].Length]);
        Assert.Equal(mips[0], rightPayload[..mips[0].Length]);
    }

    /// <summary>
    ///     Reversing the order of the tail slot's 32 stored blocks maps a level block onto every one of the nine
    ///     padding blocks of a fully stamped chain (the measurement's control: non-zero padding on 3,460 of 3,468
    ///     retail DXT1 files), so the route records 9 dropped data blocks while mip 0 (and the 32-texel level of a
    ///     64) stay exact and the tail levels are no longer the known mips. Control: the unreversed file records 0.
    /// </summary>
    [Theory]
    [InlineData(SyntheticDdx.Dxt1, 64)]
    [InlineData(SyntheticDdx.Dxt1, 32)]
    [InlineData(SyntheticDdx.Dxt5, 64)]
    [InlineData(SyntheticDdx.Dxt3, 32)]
    [InlineData(SyntheticDdx.Ati2, 64)]
    [InlineData(SyntheticDdx.Ati2, 32)]
    public void ReversedTailOrder_PutsDataInEveryPaddingBlock(uint format, int size)
    {
        var levels = size == 64 ? 7 : 6;
        var blockBytes = SyntheticXdrChain.BlockBytes(format);
        var reversed = SyntheticXdrChain.Build(format, size, levels, out var mips,
            new SyntheticXdrChain.BuildOptions { ReverseTail = true });
        var diagnostics = new DecodeDiagnostics();
        var control = new DecodeDiagnostics();

        var payload = SyntheticXdrChain.ReadDds(new DdxParser()
            .ConvertDdxToDds(reversed, new ConversionOptions { Diagnostics = diagnostics })).Payload;
        new DdxParser().ConvertDdxToDds(SyntheticXdrChain.Build(format, size, levels, out _),
            new ConversionOptions { Diagnostics = control });

        Assert.Equal(DdxXdrRoute.EngineChain, diagnostics.ThreeXdrRoute);
        Assert.Equal(9, diagnostics.DroppedTrailingDataBlocks);
        Assert.Equal(9L * blockBytes, diagnostics.DroppedTrailingBytes);
        Assert.Equal(0, control.DroppedTrailingDataBlocks);
        Assert.Equal(0L, control.DroppedTrailingBytes);
        var untouched = size == 64 ? 2 : 1;
        var tailStart = mips.Take(untouched).Sum(mip => mip.Length);
        Assert.Equal(mips.Take(untouched).SelectMany(mip => mip).ToArray(), payload[..tailStart]);
        Assert.NotEqual(mips.Skip(untouched).SelectMany(mip => mip).ToArray(), payload[tailStart..]);
    }

    /// <summary>
    ///     Each guard refuses on its own and the conversion keeps the earlier behavior: one level, mip 0 from the
    ///     first mip-0-size bytes of the stream through the macro-block permutation (recomputed here with the public
    ///     untile over the same stream), the rest of the stream counted as dropped, and the refusal named. The two G2
    ///     rows are version 3 (below 4) and version bytes 80 04 (0x8004 unsigned, negative to the engine's signed
    ///     short, so the engine never loads the file); the second passes DDXConv's own little-endian version check,
    ///     which sees the low byte 4, and is refused by the guard alone.
    /// </summary>
    [Theory]
    [InlineData("version3", "G2")]
    [InlineData("versionNegative", "G2")]
    [InlineData("formatAti1", "G3")]
    [InlineData("nonSquare", "G4")]
    [InlineData("sixteen", "G4")]
    [InlineData("partialChain", "G5")]
    [InlineData("notTiled", "G6")]
    [InlineData("baseAddress", "G7")]
    [InlineData("mipAddress", "G7")]
    [InlineData("total", "G8")]
    [InlineData("chunk", "G9")]
    [InlineData("streamTotal", "G10")]
    public void FailedGuard_KeepsTheMipZeroOnlyRoute(string broken, string guard)
    {
        var options = new SyntheticXdrChain.BuildOptions
        {
            Version = broken switch
            {
                "version3" => 3,
                "versionNegative" => 0x8004,
                _ => 4
            },
            ExtraStreamBytes = broken == "streamTotal" ? 8 : 0,
            MutateHeader = header =>
            {
                switch (broken)
                {
                    case "formatAti1":
                        header[0x2B] = 0x7B;
                        break;
                    case "nonSquare":
                        SyntheticXdrChain.WriteBigEndian(header, 0x2C, 63u | (31u << 13));
                        break;
                    case "sixteen":
                        SyntheticXdrChain.WriteBigEndian(header, 0x2C, 15u | (15u << 13));
                        break;
                    case "partialChain":
                        SyntheticXdrChain.WriteBigEndian(header, 0x34, 2u << 6);
                        break;
                    case "notTiled":
                        header[0x24] &= 0x7F;
                        break;
                    case "baseAddress":
                        header[0x2A] |= 0x10;
                        break;
                    case "mipAddress":
                        header[0x39] ^= 0x10;
                        break;
                    case "total":
                        header[0x3F] ^= 0x01;
                        break;
                    case "chunk":
                        header[0x43] ^= 0x01;
                        break;
                }
            }
        };
        var file = SyntheticXdrChain.Build(SyntheticDdx.Dxt1, 64, 7, out _, options);
        var diagnostics = new DecodeDiagnostics();

        var dds = new DdxParser().ConvertDdxToDds(file, new ConversionOptions { Diagnostics = diagnostics });
        var (width, height, mipCount, _, payload) = SyntheticXdrChain.ReadDds(dds);

        Assert.Equal(DdxXdrRoute.MipZeroOnly, diagnostics.ThreeXdrRoute);
        Assert.NotNull(diagnostics.ThreeXdrRefusal);
        Assert.StartsWith(guard + ":", diagnostics.ThreeXdrRefusal, StringComparison.Ordinal);
        Assert.Equal(1, mipCount);

        var stream = SyntheticXdrChain.DecodeStream(file);
        var format = (uint)file[0x2B];
        var expected = TextureUtilities.UntileMacroBlocks(stream, width, height,
            TextureUtilities.GetBlockSize(format), true, format);
        Assert.Equal(expected, payload[..expected.Length]);
        Assert.Equal(stream.Length - expected.Length, diagnostics.DroppedTrailingBytes);
    }

    /// <summary>A 3XDO records no route; the diagnostic options record theirs and keep one level.</summary>
    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public void OtherRoutes_AreRecorded(bool noUntile, bool forceMorton)
    {
        var diagnostics = new DecodeDiagnostics();
        var options = new ConversionOptions
            { Diagnostics = diagnostics, NoUntile = noUntile, ForceMorton = forceMorton };
        var file = noUntile || forceMorton
            ? SyntheticXdrChain.Build(SyntheticDdx.Dxt1, 64, 7, out _)
            : SyntheticDdx.Build3Xdo(64, 64, SyntheticDdx.Dxt1, SyntheticDdx.IndexStampedBlocks(1024, 8));

        var dds = new DdxParser().ConvertDdxToDds(file, options);

        Assert.Equal(1, SyntheticXdrChain.ReadDds(dds).Mips);
        Assert.Equal(noUntile || forceMorton ? DdxXdrRoute.Diagnostic : DdxXdrRoute.None,
            diagnostics.ThreeXdrRoute);
        Assert.Null(diagnostics.ThreeXdrRefusal);
    }

    /// <summary>A padding block counts only when it holds data; the route record carries its refusal.</summary>
    [Fact]
    public void Diagnostics_CountOnlyPaddingBlocksWithData()
    {
        var diagnostics = new DecodeDiagnostics();
        var data = new byte[16];
        data[15] = 1;

        diagnostics.RecordDroppedPaddingBlock(new byte[16]);
        Assert.Equal((0L, 0), (diagnostics.DroppedTrailingBytes, diagnostics.DroppedTrailingDataBlocks));

        diagnostics.RecordDroppedPaddingBlock(data);
        Assert.Equal((16L, 1), (diagnostics.DroppedTrailingBytes, diagnostics.DroppedTrailingDataBlocks));
        Assert.True(diagnostics.IsLossless);

        diagnostics.RecordThreeXdrRoute(DdxXdrRoute.MipZeroOnly, "G4: 16x16 is not a 32 or 64 texel square");
        Assert.Equal(DdxXdrRoute.MipZeroOnly, diagnostics.ThreeXdrRoute);
        Assert.StartsWith("G4:", diagnostics.ThreeXdrRefusal, StringComparison.Ordinal);
    }
}

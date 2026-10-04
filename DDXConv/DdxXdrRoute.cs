namespace DDXConv;

/// <summary>
///     Which route a 3XDR conversion took, recorded in <see cref="DecodeDiagnostics.ThreeXdrRoute" /> so a caller can
///     tell an exact chain rebuild from the mip-0-only fallback without inspecting the output.
/// </summary>
public enum DdxXdrRoute
{
    /// <summary>No 3XDR conversion recorded a route: a 3XDO, or no conversion yet.</summary>
    None = 0,

    /// <summary>
    ///     Every engine guard held: the GPU footprint was rebuilt through the engine's tiling table and every declared
    ///     level was untiled (<see cref="DdxXdrChainRebuilder" />).
    /// </summary>
    EngineChain,

    /// <summary>
    ///     A guard failed (<see cref="DecodeDiagnostics.ThreeXdrRefusal" /> names it): mip 0 only, through the
    ///     macro-block permutation, with the rest of the stream counted as dropped.
    /// </summary>
    MipZeroOnly,

    /// <summary>A diagnostic option (NoUntile or ForceMorton) chose the output.</summary>
    Diagnostic
}

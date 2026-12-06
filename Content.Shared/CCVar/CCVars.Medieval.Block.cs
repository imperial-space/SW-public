using Robust.Shared.Configuration;

namespace Content.Shared.CCVar;

public sealed partial class CCVars
{
    /// <summary>Seconds early the server may accept an active block press, capped at 100 ms.</summary>
    public static readonly CVarDef<float> BlockDesyncTolerance =
        CVarDef.Create("block.desync_tolerance", 0.1f, CVar.SERVER | CVar.REPLICATED | CVar.ARCHIVE);
}

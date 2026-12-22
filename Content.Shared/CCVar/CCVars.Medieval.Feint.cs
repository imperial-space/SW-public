using Robust.Shared.Configuration;

namespace Content.Shared.CCVar;

public sealed partial class CCVars
{
    /// <summary>Seconds a paused light or charged feint can wait for a recommit.</summary>
    public static readonly CVarDef<float> FeintPauseDuration =
        CVarDef.Create("melee.feint_pause_duration", 2f, CVar.SERVER | CVar.REPLICATED | CVar.ARCHIVE);

    /// <summary>Maximum light feint slip in seconds, before rounding to a simulation tick.</summary>
    public static readonly CVarDef<float> LightFeintSlipCap =
        CVarDef.Create("melee.light_feint_slip_cap", 0.2f, CVar.SERVER | CVar.REPLICATED | CVar.ARCHIVE);
}

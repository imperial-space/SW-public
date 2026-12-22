using Robust.Shared.Configuration;

namespace Content.Shared.Imperial.ICCVar;

public sealed partial class ICCVars
{
    /// <summary>Run observer-side melee indicator assertions; disable to print the result.</summary>
    public static readonly CVarDef<bool> MeleeIndicatorRuntimeTest =
        CVarDef.Create("hud.melee_indicator_test", false, CVar.CLIENTONLY);
}

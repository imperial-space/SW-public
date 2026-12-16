using Robust.Shared.Configuration;

namespace Content.Shared.Imperial.ICCVar;

public sealed partial class ICCVars
{
    public static readonly CVarDef<bool> MeleeIndicatorCharacterArtwork =
        CVarDef.Create("hud.melee_indicator_character_artwork", true, CVar.CLIENTONLY | CVar.ARCHIVE);

    /// <summary>
    /// Parry-window highlight mode. 0 is off, 1 is incoming when ready, and 2 is all parryable melee attacks.
    /// </summary>
    public static readonly CVarDef<int> MeleeIndicatorParryWindow =
        CVarDef.Create("hud.melee_indicator_parry_window", (int)MeleeIndicatorParryWindowMode.AllParryable,
            CVar.CLIENTONLY | CVar.ARCHIVE);
}

public enum MeleeIndicatorParryWindowMode
{
    Off = 0,
    IncomingWhenReady = 1,
    AllParryable = 2,
}

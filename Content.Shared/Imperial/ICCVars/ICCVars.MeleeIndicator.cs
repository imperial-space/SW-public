using Robust.Shared.Configuration;

namespace Content.Shared.Imperial.ICCVar;

public sealed partial class ICCVars
{
    public static readonly CVarDef<bool> MeleeIndicatorCharacterArtwork =
        CVarDef.Create("hud.melee_indicator_character_artwork", true, CVar.CLIENTONLY | CVar.ARCHIVE);
}

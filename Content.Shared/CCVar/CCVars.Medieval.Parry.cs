using Robust.Shared.Configuration;

namespace Content.Shared.CCVar;

public sealed partial class CCVars
{
    // Imperial medieval start
    /// <summary>Seconds to hold a parryable melee hit and accept late parries. Clamped to 0-100 ms before tick rounding.</summary>
    public static readonly CVarDef<float> ParryConfirmationBuffer =
        CVarDef.Create("parry.confirmation_buffer", 0.075f, CVar.SERVER | CVar.REPLICATED | CVar.ARCHIVE);

    /// <summary>Replace an eligible queued melee attack with a counterattack after a successful parry.</summary>
    public static readonly CVarDef<bool> ParryCounterattacksEnabled =
        CVarDef.Create("parry.counterattacks_enabled", true, CVar.SERVER | CVar.REPLICATED | CVar.ARCHIVE);
    // Imperial medieval end

    public static readonly CVarDef<float> ParryDesyncTolerance =
        CVarDef.Create("parry.desync_tolerance", 0.1f, CVar.SERVER | CVar.REPLICATED | CVar.ARCHIVE);

    public static readonly CVarDef<int> ParryReadySoundType =
        CVarDef.Create("parry.ready_sound_type", 0, CVar.CLIENT | CVar.ARCHIVE);
}


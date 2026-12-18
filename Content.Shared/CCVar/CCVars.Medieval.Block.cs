using Robust.Shared.Configuration;

namespace Content.Shared.CCVar;

public sealed partial class CCVars
{
    public static readonly CVarDef<float> RegularBlockDuration =
        CVarDef.Create("block.regular_duration", 0.6f, CVar.SERVER | CVar.REPLICATED | CVar.ARCHIVE);

    public static readonly CVarDef<float> BlockReuseInterval =
        CVarDef.Create("block.reuse_interval", 1.8f, CVar.SERVER | CVar.REPLICATED | CVar.ARCHIVE);

    public static readonly CVarDef<float> HastyBlockDurationMultiplier =
        CVarDef.Create("block.hasty_duration_multiplier", 0.75f, CVar.SERVER | CVar.REPLICATED | CVar.ARCHIVE);

    public static readonly CVarDef<float> HastyBlockEffectMultiplier =
        CVarDef.Create("block.hasty_effect_multiplier", 0.5f, CVar.SERVER | CVar.REPLICATED | CVar.ARCHIVE);

    public static readonly CVarDef<float> OffBalanceDuration =
        CVarDef.Create("block.off_balance_duration", 1f, CVar.SERVER | CVar.REPLICATED | CVar.ARCHIVE);

    public static readonly CVarDef<float> OffBalancePoiseMultiplier =
        CVarDef.Create("block.off_balance_poise_multiplier", 1.2f, CVar.SERVER | CVar.REPLICATED | CVar.ARCHIVE);

    /// <summary>Seconds early the server may accept an active block press, capped at 100 ms.</summary>
    public static readonly CVarDef<float> BlockDesyncTolerance =
        CVarDef.Create("block.desync_tolerance", 0.1f, CVar.SERVER | CVar.REPLICATED | CVar.ARCHIVE);

    /// <summary>Opt-in Guard Power experiment. Legacy blocking remains the default.</summary>
    public static readonly CVarDef<bool> GuardPowerEnabled =
        CVarDef.Create("block.guard_power_enabled", false, CVar.SERVER | CVar.REPLICATED | CVar.ARCHIVE);

    public static readonly CVarDef<float> GuardPowerRecoveryPerSecond =
        CVarDef.Create("block.guard_power_recovery_per_second", 1f, CVar.SERVER | CVar.REPLICATED | CVar.ARCHIVE);

    public static readonly CVarDef<float> GuardPowerWeaponDrain =
        CVarDef.Create("block.guard_power_weapon_drain", 0.5f, CVar.SERVER | CVar.REPLICATED | CVar.ARCHIVE);

    public static readonly CVarDef<float> GuardPowerOffBalanceDuration =
        CVarDef.Create("block.guard_power_off_balance_duration", 15f, CVar.SERVER | CVar.REPLICATED | CVar.ARCHIVE);

    public static readonly CVarDef<float> GuardPowerBreakRecoveryFraction =
        CVarDef.Create("block.guard_power_break_recovery_fraction", 1f, CVar.SERVER | CVar.REPLICATED | CVar.ARCHIVE);
}

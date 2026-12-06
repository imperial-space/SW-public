using Robust.Shared.Prototypes;
using Content.Shared.Imperial.Medieval.Blocking;

namespace Content.Shared.Imperial.Medieval.Poise.LightAttack;

/// <summary>Reusable stamina and visible wind-up settings.</summary>
[Prototype("advancedAttackPreset")]
public sealed partial class AdvancedAttackPresetPrototype : IPrototype
{
    [IdDataField]
    public string ID { get; private set; } = default!;

    [DataField]
    public ProtoId<MedievalBlockProfilePrototype> BlockProfile = "WeaponBlockMedium";

    [DataField]
    public bool LightPenetrates;

    [DataField]
    public bool ChargedPenetrates;

    [DataField]
    public bool RequiresTwoHandedGrip;

    /// <summary>Percentage of physical melee damage available only with both hands on the weapon.</summary>
    [DataField]
    public int TwoHandedDamagePercent;

    [DataField]
    public float StaminaCost = 5f;

    /// <summary>Whether this preset grants a charged attack. Omit to use legacy weapon configuration.</summary>
    [DataField]
    public bool? ChargeEnabled;

    /// <summary>Total damage multiplier at full charge for preset-granted attacks.</summary>
    [DataField]
    public float ChargeDamageMultiplier = 2f;

    /// <summary>Stamina spent when a charged attack commits.</summary>
    [DataField]
    public float? ChargeStaminaCost;

    /// <summary>Walk and sprint speed multiplier during a committed charge.</summary>
    [DataField]
    public float? ChargeMoveSpeedMultiplier;

    [DataField]
    public float Windup = 0.4f;

    /// <summary>Light attack raycast width in degrees.</summary>
    [DataField]
    public float RaycastArc = 30f;

    /// <summary>Charged attack raycast width in degrees. Omit to use MeleeWeapon.angle.</summary>
    [DataField]
    public float? ChargedRaycastArc;

    /// <summary>Minimum time spent charging before the final strike is prepared, in seconds.</summary>
    [DataField]
    public float ChargeWindup = 0.6f;

    /// <summary>Time to reach full charge, in seconds. Omit to use ChargedAttack.maxAttackTime.</summary>
    [DataField]
    public float? MaxChargeTime;

    /// <summary>Duration of the red strike cue after charge release and preparation, in seconds.</summary>
    [DataField]
    public float ChargeStrikeWindup = 0.4f;

    [DataField]
    public EntProtoId WindupEffect = "MedievalAdvancedLightAttackCue";
}

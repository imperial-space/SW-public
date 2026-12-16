using Robust.Shared.Prototypes;
using Robust.Shared.Serialization;
using Robust.Shared.Serialization.TypeSerializers.Implementations.Custom.Prototype.Array;
using Content.Shared.Imperial.Medieval.Blocking;

namespace Content.Shared.Imperial.Medieval.Poise.LightAttack;

/// <summary>Reusable attack settings.</summary>
[Prototype("advancedAttackPreset")]
public sealed partial class AdvancedAttackPresetPrototype : IPrototype, IInheritingPrototype, ISerializationHooks
{
    [IdDataField]
    public string ID { get; private set; } = default!;

    [ParentDataField(typeof(PrototypeIdArraySerializer<AdvancedAttackPresetPrototype>))]
    public string[]? Parents { get; private set; }

    [AbstractDataField, NeverPushInheritance]
    public bool Abstract { get; private set; }

    [DataField]
    public ProtoId<MedievalBlockProfilePrototype> BlockProfile = "WeaponBlockMedium";

    /// <summary>Skill action slots and implementation components granted to weapons using this preset.</summary>
    [DataField]
    public ComponentRegistry CombatSkillComponents = new();

    [DataField]
    public bool LightPenetrates;

    [DataField]
    public bool ChargedPenetrates;

    [DataField]
    public bool RequiresTwoHandedGrip;

    /// <summary>Percentage of physical melee damage available only with both hands on the weapon.</summary>
    [DataField]
    public int TwoHandedDamagePercent;

    /// <summary>Whether this preset grants a charged attack. Omit to use legacy weapon configuration.</summary>
    [DataField]
    public bool? ChargeEnabled;

    /// <summary>Total damage multiplier at full charge for preset-granted attacks.</summary>
    [DataField]
    public float ChargeDamageMultiplier = 2f;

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

    /// <summary>Fraction of the full health damage bonus applied at minimum charge.</summary>
    [DataField]
    public float MinimumChargeDamageFraction = 0.10f;

    /// <summary>Fraction of the full poise damage bonus applied at minimum charge.</summary>
    [DataField]
    public float MinimumChargePoiseFraction = 0.50f;

    /// <summary>Multiplier on the base attack cooldown after a charged strike.</summary>
    [DataField]
    public float ChargedRecoveryMultiplier = 1f;

    [DataField]
    public EntProtoId WindupEffect = "MedievalAdvancedLightAttackCue";

    void ISerializationHooks.AfterDeserialization()
    {
        if (!(MinimumChargeDamageFraction is >= 0f and <= 1f))
            throw new InvalidOperationException($"advancedAttackPreset '{ID}' requires minimumChargeDamageFraction between 0 and 1.");
        if (!(MinimumChargePoiseFraction is >= 0f and <= 1f))
            throw new InvalidOperationException($"advancedAttackPreset '{ID}' requires minimumChargePoiseFraction between 0 and 1.");
        if (!float.IsFinite(ChargedRecoveryMultiplier) || ChargedRecoveryMultiplier <= 0f)
            throw new InvalidOperationException($"advancedAttackPreset '{ID}' requires a positive, finite chargedRecoveryMultiplier.");
    }
}

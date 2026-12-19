using Content.Shared.Damage;
using Content.Shared.Imperial.Medieval.NPCCombat.Prototypes;
using Robust.Shared.Prototypes;
using Robust.Shared.Serialization;

namespace Content.Shared.Imperial.Medieval.NPCCombat;

/// <summary>Opt-in settings for intrinsic heavy swings and AI attack history.</summary>
[RegisterComponent]
public sealed partial class NpcHeavyAttackComponent : Component
{
    [DataField] public ProtoId<NpcDamageProfilePrototype>? HeavyDamageProfile;
    [DataField] public ProtoId<NpcAttackSpeedPresetPrototype>? HeavyAttackSpeed;
    [DataField] public ProtoId<NpcHeavyDamagePresetPrototype> HeavyDamageMultiplier = "Medium";

    /// <summary>Per-NPC multiplier for testing. Takes precedence over the heavy damage preset.</summary>
    [DataField] public float? HeavyDamageMultiplierOverride;

    /// <summary>Poise damage per budget point assigned to poise on heavy attacks.</summary>
    [DataField] public float HeavyPoiseDamageMultiplier = 2f;

    [DataField] public ProtoId<NpcHeavyChancePresetPrototype> HeavyAttackProbability = "Low";
    [DataField] public ProtoId<NpcAttackArcPresetPrototype> HeavyAttackArc = "Normal";
    [DataField] public float? HeavyAttackArcOverride;
    [DataField] public float? HeavyAttackRange;
    [DataField] public bool HeavyAttackPenetrates;

    [ViewVariables] internal int ConsecutiveNormals;
}

/// <summary>Resolved intrinsic heavy swing settings.</summary>
[Serializable, NetSerializable]
public sealed record NpcHeavyStrike(float Windup, TimeSpan Recovery, float Range, float ArcDegrees,
    DamageSpecifier Damage, int PoiseDamage, DamageSpecifier? ArmorPiercingDamage, bool Penetrates);

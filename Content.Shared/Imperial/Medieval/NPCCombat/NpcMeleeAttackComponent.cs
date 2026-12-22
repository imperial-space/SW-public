using Content.Shared.Damage;
using Content.Shared.Damage.Prototypes;
using Content.Shared.Imperial.Medieval.NPCCombat.Prototypes;
using Robust.Shared.Prototypes;

namespace Content.Shared.Imperial.Medieval.NPCCombat;

/// <summary>Base offensive configuration for intrinsic NPC melee attacks, independent of optional heavy attacks.</summary>
[RegisterComponent]
public sealed partial class NpcMeleeAttackComponent : Component
{
    // Keep the old explicit budget for existing opt-in prototypes.
    [DataField] public double? DamageBudget;
    [DataField] public ProtoId<NpcDamageBudgetPresetPrototype> DamageBudgetPreset = "NormalIII";
    [DataField] public double? DamageBudgetOverride;

    /// <summary>Poise damage per budget point assigned to poise on normal attacks.</summary>
    [DataField] public float PoiseDamageMultiplier = 2f;

    // Fallback for existing prototypes. A Radiation entry in SpecialDamageShares takes precedence.
    [DataField] public float RadiationHealthShare;

    /// <summary>Fractions of health damage after allocating poise, keyed by damage type.</summary>
    [DataField] public Dictionary<ProtoId<DamageTypePrototype>, float> SpecialDamageShares = new();

    /// <summary>Fractions of the same health damage pool that bypass armor and resistances.</summary>
    [DataField] public Dictionary<ProtoId<DamageTypePrototype>, float> ArmorPiercingDamageShares = new();

    public DamageSpecifier? ArmorPiercingDamage;

    [DataField(required: true)] public ProtoId<NpcDamageProfilePrototype> DamageProfile;
    [DataField] public ProtoId<NpcAttackSpeedPresetPrototype> AttackSpeed = "Normal";
    [DataField] public ProtoId<NpcAttackRangePresetPrototype> AttackRange = "Normal";
    [DataField] public float? AttackRangeOverride;
    [DataField] public ProtoId<NpcAttackArcPresetPrototype> AttackArc = "Normal";
    [DataField] public float? AttackArcOverride;
}

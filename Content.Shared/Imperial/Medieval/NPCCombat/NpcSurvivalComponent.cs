using Content.Shared.Imperial.Medieval.NPCCombat.Prototypes;
using Robust.Shared.Prototypes;

namespace Content.Shared.Imperial.Medieval.NPCCombat;

/// <summary>Opt-in poise, stamina, and incoming damage settings for NPCs.</summary>
[RegisterComponent]
public sealed partial class NpcSurvivalComponent : Component
{
    [DataField] public ProtoId<NpcPoisePresetPrototype> PoisePreset = "NormalI";
    [DataField] public int? PoiseThresholdOverride;

    /// <summary>Retains the NPC's protections and defenses during a poise break. Stagger immunity is separate.</summary>
    [DataField] public bool PoiseBreakImmune;
    [DataField] public bool StaggerImmune;
    [DataField] public TimeSpan StaggerDuration = TimeSpan.FromSeconds(5);
    [DataField] public TimeSpan PoiseRecoveryDelay = TimeSpan.FromSeconds(30);
    [DataField] public TimeSpan PoiseRecoveryInterval = TimeSpan.FromSeconds(2);
    [DataField] public int PoiseRecoveryPerTick = 5;
    [DataField] public bool StaminaDamageImmune = true;
    [DataField] public bool UsesAttackStamina;

    [DataField] public ProtoId<NpcPhysicalResistanceProfilePrototype> PhysicalResistance = "Neutral";
    [DataField] public ProtoId<NpcResistanceTierPrototype> PhysicalTier = "I";
    [DataField] public bool DisablePhysicalWeakStat;
    [DataField] public ProtoId<NpcMagicalResistanceProfilePrototype> MagicalResistance = "Neutral";
    [DataField] public ProtoId<NpcResistanceTierPrototype> MagicalTier = "I";
    [DataField] public bool MagicalImmunity;
    [DataField] public bool EnableWeaknesses = true;
    [DataField] public ProtoId<NpcBiologicalResistanceProfilePrototype> BiologicalResistance = "Living";
    [DataField] public ProtoId<NpcExplosionResistanceProfilePrototype> ExplosionResistance = "None";
}

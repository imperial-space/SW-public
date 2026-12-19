using Content.Shared.Imperial.Medieval.NPCCombat.Prototypes;
using Robust.Shared.GameStates;
using Robust.Shared.Map;
using Robust.Shared.Prototypes;

namespace Content.Shared.Imperial.Medieval.NPCCombat;

/// <summary>Defensive moves are independent opt-ins.</summary>
[RegisterComponent, NetworkedComponent, AutoGenerateComponentState]
public sealed partial class NpcDefenseComponent : Component
{
    [DataField, AutoNetworkedField] public ProtoId<NpcActiveBlockProfilePrototype>? BlockProfile;
    [DataField] public ProtoId<NpcDefensiveChancePresetPrototype> BlockChance = "High";
    [DataField] public TimeSpan? BlockChanceDecayDelayOverride;
    [DataField] public float? BlockChanceDecayPerSecondOverride;
    [DataField] public HashSet<NpcMeleeAttackType>? BlockAttackTypes;
    [DataField, AutoNetworkedField] public float BlockWindow = 0.5f;
    [DataField, AutoNetworkedField] public float BlockCooldown = 2f;
    [DataField, AutoNetworkedField] public float BlockArc = 135f;

    [DataField, AutoNetworkedField] public ProtoId<NpcShieldStanceProfilePrototype>? StanceProfile;
    [DataField, AutoNetworkedField] public bool IntrinsicShield;
    [DataField, AutoNetworkedField] public float StanceArc = 135f;
    [DataField] public float StanceEnterRange = 2f;
    [DataField] public float StanceExitRange = 2.5f;
    [DataField] public TimeSpan ProjectileStanceDuration = TimeSpan.FromSeconds(4);

    [DataField, AutoNetworkedField] public ProtoId<NpcDefensiveChancePresetPrototype>? ParryChance;
    [DataField] public TimeSpan? ParryChanceDecayDelayOverride;
    [DataField] public float? ParryChanceDecayPerSecondOverride;
    [DataField] public HashSet<NpcMeleeAttackType>? ParryAttackTypes;
    [DataField] public float ParryWindow = 0.2f;
    [DataField] public float ParryCooldown = 4f;
    [DataField, AutoNetworkedField] public float ParryArc = 90f;
    [DataField] public bool AllowPerfectParry;
}

public enum NpcMeleeAttackType
{
    Normal,
    Heavy,
}

/// <summary>Pre-strike snapshot for authoritative NPC reactions.</summary>
[ByRefEvent]
public readonly record struct NpcMeleeThreatEvent(EntityUid Attacker, EntityUid Weapon, uint AttackId,
    TimeSpan Strikes, MapCoordinates Origin, Angle Heading, float Range, float ArcDegrees, NpcMeleeAttackType AttackType,
    bool ParryAble);

[ByRefEvent]
public readonly record struct NpcProjectileThreatEvent(EntityUid? Shooter);

[ByRefEvent]
public readonly record struct NpcDefensivePressureEvent;

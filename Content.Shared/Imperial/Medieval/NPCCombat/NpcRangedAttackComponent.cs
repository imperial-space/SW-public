using Content.Shared.Imperial.Medieval.NPCCombat.Prototypes;
using Robust.Shared.Audio;
using Robust.Shared.GameStates;
using Robust.Shared.Maths;
using Robust.Shared.Prototypes;

namespace Content.Shared.Imperial.Medieval.NPCCombat;

/// <summary>Settings for a ranged attack built into an NPC.</summary>
[RegisterComponent, NetworkedComponent, AutoGenerateComponentState]
public sealed partial class NpcRangedAttackComponent : Component
{
    [DataField(required: true)] public ProtoId<NpcProjectileSpritePrototype> ProjectileSprite;
    [DataField] public NpcProjectileBehavior ProjectileBehavior;
    [DataField] public float ProjectileSpeed = 8f;
    [DataField] public float HomingTurnRate = 180f;
    [DataField] public float HomingLifetime = 5f;

    [DataField] public ProtoId<NpcDamageBudgetPresetPrototype> DamageBudgetPreset = "NormalII";
    [DataField] public double? DamageBudgetOverride;
    [DataField(required: true)] public ProtoId<NpcRangedDamageProfilePrototype> DamageProfile;
    [DataField] public float PoiseDamageMultiplier = 2f;
    [DataField] public NpcRangedExplosionSettings? Explosion;

    [DataField(required: true)] public ProtoId<NpcRangedTimingPresetPrototype> TimingPreset;
    [DataField] public float WindupMovementMultiplier = 1f;
    [DataField] public SoundSpecifier? WindupSound;
    [DataField] public int AmmoCapacity = 1;
    [DataField] public float RechargeCooldown = 2f;

    /// <summary>Multiplier for the preset's stamina expenditure on a successful possessed shot.</summary>
    [DataField] public float ShotStaminaMultiplier = 3f;

    [DataField] public NpcRangedAiSettings Ai = new();

    [AutoNetworkedField] public float FireDelay;
    [AutoNetworkedField] public float ReleaseCueTime;
    [AutoNetworkedField] public float Recovery;
    [AutoNetworkedField] public float PlayerShotStaminaCost;
    public EntityUid? AimTarget;
    internal bool Releasing;
}

[ByRefEvent]
public record struct NpcRangedReleaseEvent(Angle Aim, EntityUid? Target)
{
    public bool Cancelled;
}

public enum NpcProjectileBehavior : byte
{
    Straight,
    Homing,
}

public enum NpcRangedReadiness : byte
{
    Unavailable,
    Recovering,
    Depleted,
    Ready,
}

public enum NpcAttackPriority : byte
{
    Melee,
    Ranged,
}

[DataDefinition]
public sealed partial class NpcRangedAiSettings
{
    [DataField] public NpcAttackPriority Priority = NpcAttackPriority.Melee;
    [DataField] public float MaintainDistance = 7f;
    [DataField] public float MinimumShootDistance = 3f;
    [DataField] public float MaximumShootDistance = 10f;
    [DataField] public int SaturationThreshold = 2;
    /// <summary>Chance for a melee-priority NPC to choose a ready ranged attack.</summary>
    [DataField] public float RangedAttackChance;
}

[DataDefinition]
public sealed partial class NpcRangedExplosionSettings
{
    [DataField(required: true)] public ProtoId<NpcRangedExplosionTypePrototype> Type;
    [DataField(required: true)] public ProtoId<NpcRangedExplosionRadiusPrototype> Radius;
    [DataField(required: true)] public float BudgetShare;
}

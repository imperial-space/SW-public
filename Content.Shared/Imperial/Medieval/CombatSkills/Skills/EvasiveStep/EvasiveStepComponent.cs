using Content.Shared.Damage;
using Content.Shared.Imperial.Medieval.Poise.LightAttack;
using Robust.Shared.GameStates;
using Robust.Shared.Serialization;

namespace Content.Shared.Imperial.Medieval.CombatSkills;

public sealed partial class EvasiveStepComponent
{
    [DataField, AutoNetworkedField] public float MaxDistance = 3f;
    [DataField, AutoNetworkedField] public float DashDuration = 0.2f;
    [DataField, AutoNetworkedField] public bool RequireHeldSource = true;
    [DataField, AutoNetworkedField] public bool CancelOnBlock = true;
    [DataField, AutoNetworkedField] public bool RequireGrounded = true;

    // Keep the existing feint technique independent of the dedicated attack.
    [DataField, AutoNetworkedField] public float FeintPauseExtension = 1f;
    [DataField, AutoNetworkedField] public float FeintDamageBonusPerDash = 1f;
    [DataField, AutoNetworkedField] public float AttackWindupExtensionPerDash = 0.5f;
    [DataField, AutoNetworkedField] public float AttackDamageBonusPerDash = 0.3f;

    [DataField, AutoNetworkedField]
    public DamageSpecifier AttackDamage = new()
    {
        DamageDict = new()
        {
            { "Piercing", 12 },
            { "Slash", 2 },
        },
    };
    [DataField, AutoNetworkedField] public int AttackPoiseDamage = 10;
    [DataField, AutoNetworkedField] public float AttackStaminaDamage = 10f;
    [DataField, AutoNetworkedField] public float AttackWindup = 1f;
    [DataField, AutoNetworkedField] public float AttackRecovery = 0.1f;
    [DataField, AutoNetworkedField] public float AttackRange = 1.5f;
    [DataField, AutoNetworkedField] public float AttackArc = 45f;
    [DataField, AutoNetworkedField] public string AttackAnimation = "CP14WeaponArcThrust";
    [DataField, AutoNetworkedField] public float AttackAnimationAngle = 45f;
    [DataField, AutoNetworkedField] public float AttackAnimationRotation;
    [DataField, AutoNetworkedField] public float AttackAnimationLength = 0.45f;
    [DataField, AutoNetworkedField] public float AttackAnimationOffset = 0.8f;
    [DataField, AutoNetworkedField] public bool AttackResistanceBypass;

    public AdvancedSkillAttackSettings GetAttackSettings() => new()
    {
        // Advanced Combat clones this profile when the attack is accepted.
        Damage = AttackDamage,
        PoiseDamage = AttackPoiseDamage,
        StaminaDamage = AttackStaminaDamage,
        WindupSeconds = AttackWindup,
        RecoverySeconds = AttackRecovery,
        Range = AttackRange,
        RaycastArcDegrees = AttackArc,
        Animation = AttackAnimation,
        AnimationAngleDegrees = AttackAnimationAngle,
        AnimationRotationDegrees = AttackAnimationRotation,
        AnimationLength = AttackAnimationLength,
        AnimationOffset = AttackAnimationOffset,
        ResistanceBypass = AttackResistanceBypass,
        BypassWeaponReadiness = BypassWeaponReadiness,
        RequireCombatMode = RequireCombatMode,
    };
}

[Serializable, NetSerializable]
public enum EvasiveStepMode : byte
{
    SkillAttack,
    PendingFeint,
}

/// <summary>Only skill-specific data frozen for reuses. Core owns the sequence and attack reference.</summary>
[RegisterComponent, NetworkedComponent, AutoGenerateComponentState]
public sealed partial class EvasiveStepRuntimeComponent : Component
{
    [AutoNetworkedField] public EvasiveStepMode Mode;
    [AutoNetworkedField] public float MaxDistance;
    [AutoNetworkedField] public float DashDuration;
    [AutoNetworkedField] public float Extension;
    [AutoNetworkedField] public float DamageBonus;
    [AutoNetworkedField] public SkillMovementFlags MovementFlags;
}

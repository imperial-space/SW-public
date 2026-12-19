using Content.Shared.Damage;
using Content.Shared.Imperial.Medieval.Poise.LightAttack;
using Robust.Shared.GameStates;

namespace Content.Shared.Imperial.Medieval.CombatSkills;

public sealed partial class DoubleSlashComponent
{
    [DataField, AutoNetworkedField] public DamageSpecifier FirstDamage = new()
    {
        DamageDict = new()
        {
            { "Slash", 14 },
            { "Piercing", 3 }
        }
    };
    [DataField, AutoNetworkedField] public DamageSpecifier SecondDamage = new()
    {
        DamageDict = new()
        {
            { "Slash", 16 },
            { "Piercing", 5 }
        }
    };
    [DataField, AutoNetworkedField] public int FirstPoiseDamage = 5;
    [DataField, AutoNetworkedField] public int SecondPoiseDamage = 8;
    [DataField, AutoNetworkedField] public float FirstWindup = 0.45f;

    // Seconds from the first swing to the second, rounded up to simulation ticks.
    // The existing parry linger can catch both strikes at the default spacing.
    [DataField, AutoNetworkedField] public float SecondWindup = 0.25f;
    [DataField, AutoNetworkedField] public float Recovery = 0.8f;
    [DataField, AutoNetworkedField] public float AttackRange = 1.5f;
    [DataField, AutoNetworkedField] public float AttackArc = 90f;
    [DataField, AutoNetworkedField] public string AttackAnimation = "CP14WeaponArcSlash";

    public AdvancedSkillAttackSettings GetAttack(bool second) => new()
    {
        SequenceStage = second ? 2 : 1,
        Damage = second ? SecondDamage : FirstDamage,
        PoiseDamage = second ? SecondPoiseDamage : FirstPoiseDamage,
        WindupSeconds = second ? SecondWindup : FirstWindup,
        RecoverySeconds = second ? Recovery : 0f,
        Range = AttackRange,
        RaycastArcDegrees = AttackArc,
        Animation = AttackAnimation,
        AnimationAngleDegrees = AttackArc,
        AnimationLength = second ? 0.35f : SecondWindup,
        SwingLeft = second,
        AllowPerfectParry = false,
        ApplyParryLockout = false,
        AllowParryCounterattack = false,
    };
}

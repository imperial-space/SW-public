using Content.Shared.Damage;
using Content.Shared.Imperial.Medieval.Poise.LightAttack;
using Robust.Shared.GameStates;

namespace Content.Shared.Imperial.Medieval.CombatSkills;

/// <summary>Configures two successive swings with separate damage profiles and shared reach.</summary>
// Настройки двух последовательных ударов с разным уроном и общей дальностью.
public sealed partial class DoubleSlashComponent
{
    /// <summary>Damage by type for the opening swing.</summary>
    // Урон по типам для первого удара.
    [DataField, AutoNetworkedField] public DamageSpecifier FirstDamage = new()
    {
        DamageDict = new()
        {
            { "Slash", 14 },
            { "Piercing", 3 }
        }
    };
    /// <summary>Damage by type for the follow-up swing.</summary>
    // Урон по типам для второго удара.
    [DataField, AutoNetworkedField] public DamageSpecifier SecondDamage = new()
    {
        DamageDict = new()
        {
            { "Slash", 16 },
            { "Piercing", 5 }
        }
    };
    /// <summary>Poise damage dealt by the opening swing.</summary>
    // Урон стойке от первого удара.
    [DataField, AutoNetworkedField] public int FirstPoiseDamage = 5;
    /// <summary>Poise damage dealt by the follow-up swing.</summary>
    // Урон стойке от второго удара.
    [DataField, AutoNetworkedField] public int SecondPoiseDamage = 8;
    /// <summary>Seconds from activation to the opening swing.</summary>
    // Время в секундах от активации до первого удара.
    [DataField, AutoNetworkedField] public float FirstWindup = 0.45f;

    // Seconds from the first swing to the second, rounded up to simulation ticks.
    // The existing parry linger can catch both strikes at the default spacing.
    // Интервал между ударами в секундах с округлением вверх до целого числа тиков. При стандартном интервале одно
    // парирование может отразить оба удара.
    [DataField, AutoNetworkedField] public float SecondWindup = 0.25f;
    /// <summary>Recovery in seconds after the second swing only.</summary>
    // Время восстановления в секундах. Применяется только после второго удара.
    [DataField, AutoNetworkedField] public float Recovery = 0.8f;
    /// <summary>Maximum reach of the attack in meters.</summary>
    // Максимальная дальность атаки в метрах.
    [DataField, AutoNetworkedField] public float AttackRange = 1.5f;
    /// <summary>Width of the hit detection arc in degrees.</summary>
    // Угол сектора проверки попаданий в градусах.
    [DataField, AutoNetworkedField] public float AttackArc = 90f;
    /// <summary>Animation prototype played for the attack.</summary>
    // Прототип анимации атаки.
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

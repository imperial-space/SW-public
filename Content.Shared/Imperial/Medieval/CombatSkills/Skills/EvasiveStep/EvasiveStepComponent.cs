using Content.Shared.Damage;
using Content.Shared.Imperial.Medieval.Poise.LightAttack;
using Robust.Shared.GameStates;
using Robust.Shared.Serialization;

namespace Content.Shared.Imperial.Medieval.CombatSkills;

/// <summary>Configures a dash that starts a dedicated attack or extends a pending feint.</summary>
// Настройки рывка, который начинает собственную атаку навыка или продлевает текущий финт.
public sealed partial class EvasiveStepComponent
{
    /// <summary>Maximum distance of one dash in meters.</summary>
    // Максимальная дальность одного рывка в метрах.
    [DataField, AutoNetworkedField] public float MaxDistance = 3f;
    /// <summary>Seconds allotted to one dash.</summary>
    // Длительность рывка в секундах. При той же дистанции меньшее значение ускоряет рывок.
    [DataField, AutoNetworkedField] public float DashDuration = 0.2f;
    /// <summary>Require the user to keep holding the source item during the dash.</summary>
    // Во время рывка персонаж должен продолжать держать предмет, предоставивший навык.
    [DataField, AutoNetworkedField] public bool RequireHeldSource = true;
    /// <summary>Stop movement on a block commitment or shield stance.</summary>
    // Остановить движение при начале блока или переходе в стойку со щитом.
    [DataField, AutoNetworkedField] public bool CancelOnBlock = true;
    /// <summary>Require ground contact for dash movement.</summary>
    // Для рывка требуется контакт с землёй.
    [DataField, AutoNetworkedField] public bool RequireGrounded = true;

    // Keep the existing feint technique independent of the dedicated attack.
    // Механика финта работает независимо от собственной атаки навыка.
    /// <summary>Seconds added to the pending feint pause per dash.</summary>
    // На сколько секунд каждый рывок продлевает паузу финта.
    [DataField, AutoNetworkedField] public float FeintPauseExtension = 1f;
    /// <summary>Damage bonus applied to the pending feint for each dash.</summary>
    // Бонус к урону текущего финта за каждый рывок.
    [DataField, AutoNetworkedField] public float FeintDamageBonusPerDash = 1f;
    /// <summary>Seconds added to the dedicated attack's windup by each follow-up dash.</summary>
    // На сколько секунд каждый повторный рывок продлевает замах атаки навыка.
    [DataField, AutoNetworkedField] public float AttackWindupExtensionPerDash = 0.5f;
    /// <summary>Amount added to the damage multiplier per dash, including the first.</summary>
    // Каждый рывок увеличивает множитель урона. При значении 0.3 первый рывок даёт множитель 1.3.
    [DataField, AutoNetworkedField] public float AttackDamageBonusPerDash = 0.3f;

    /// <summary>Base damage by type for the dedicated attack before dash bonuses.</summary>
    // Базовый урон атаки навыка по типам до применения бонусов за рывки.
    [DataField, AutoNetworkedField]
    public DamageSpecifier AttackDamage = new()
    {
        DamageDict = new()
        {
            { "Piercing", 12 },
            { "Slash", 2 },
        },
    };
    /// <summary>Poise damage dealt by the dedicated attack.</summary>
    // Урон стойке от атаки навыка.
    [DataField, AutoNetworkedField] public int AttackPoiseDamage = 10;
    /// <summary>Stamina damage dealt by the dedicated attack.</summary>
    // Урон выносливости от атаки навыка.
    [DataField, AutoNetworkedField] public float AttackStaminaDamage = 10f;
    /// <summary>Initial windup in seconds before follow-up dashes extend it.</summary>
    // Начальная длительность замаха в секундах до продления повторными рывками.
    [DataField, AutoNetworkedField] public float AttackWindup = 1f;
    /// <summary>Recovery in seconds after the dedicated attack.</summary>
    // Время восстановления после атаки навыка в секундах.
    [DataField, AutoNetworkedField] public float AttackRecovery = 0.1f;
    /// <summary>Maximum reach of the attack in meters.</summary>
    // Максимальная дальность атаки в метрах.
    [DataField, AutoNetworkedField] public float AttackRange = 1.5f;
    /// <summary>Width of the hit detection arc in degrees.</summary>
    // Угол сектора проверки попаданий в градусах.
    [DataField, AutoNetworkedField] public float AttackArc = 45f;
    /// <summary>Animation prototype played for the attack.</summary>
    // Прототип анимации атаки.
    [DataField, AutoNetworkedField] public string AttackAnimation = "CP14WeaponArcThrust";
    /// <summary>Visual arc in degrees, independent of the hit detection arc.</summary>
    // Угол визуальной дуги в градусах, независимый от сектора проверки попаданий.
    [DataField, AutoNetworkedField] public float AttackAnimationAngle = 45f;
    /// <summary>Rotation of the attack animation in degrees.</summary>
    // Поворот анимации атаки в градусах.
    [DataField, AutoNetworkedField] public float AttackAnimationRotation;
    /// <summary>Duration of the attack animation in seconds.</summary>
    // Длительность анимации атаки в секундах.
    [DataField, AutoNetworkedField] public float AttackAnimationLength = 0.45f;
    /// <summary>Offset of the attack animation from the attacker.</summary>
    // Смещение анимации атаки относительно атакующего.
    [DataField, AutoNetworkedField] public float AttackAnimationOffset = 0.8f;
    /// <summary>Whether the dedicated attack bypasses damage resistance.</summary>
    // Игнорирует ли атака навыка сопротивление урону.
    [DataField, AutoNetworkedField] public bool AttackResistanceBypass;

    public AdvancedSkillAttackSettings GetAttackSettings() => new()
    {
        // Advanced Combat clones this profile when the attack is accepted.
        // При принятии атаки система Advanced Combat копирует этот профиль.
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
// Здесь сохраняются только данные навыка для повторных активаций. Серией и ссылкой на атаку управляет Core.
[RegisterComponent, NetworkedComponent, AutoGenerateComponentState]
public sealed partial class EvasiveStepRuntimeComponent : Component
{
    /// <summary>Whether follow-up dashes modify the dedicated attack or an existing feint.</summary>
    // Изменяют ли повторные рывки собственную атаку навыка или текущий финт.
    [AutoNetworkedField] public EvasiveStepMode Mode;
    /// <summary>Maximum distance of one dash in meters.</summary>
    // Максимальная дальность одного рывка в метрах.
    [AutoNetworkedField] public float MaxDistance;
    /// <summary>Seconds allotted to one dash.</summary>
    // Длительность рывка в секундах. При той же дистанции меньшее значение ускоряет рывок.
    [AutoNetworkedField] public float DashDuration;
    /// <summary>Seconds added to the windup or feint pause on reuse.</summary>
    // На сколько секунд повторная активация продлевает замах или паузу финта.
    [AutoNetworkedField] public float Extension;
    /// <summary>Per-dash damage bonus selected for the current mode.</summary>
    // Бонус к урону за рывок для выбранного режима.
    [AutoNetworkedField] public float DamageBonus;
    /// <summary>Movement conditions retained for follow-up dashes.</summary>
    // Условия перемещения, сохранённые для повторных рывков.
    [AutoNetworkedField] public SkillMovementFlags MovementFlags;
}
